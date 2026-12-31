//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500UCSintranBootTests.cs
// PURPOSE: MILESTONE 16 - boot the REAL SINTRAN III L (BIGDISK0-L SMD image)
//          on the emulated ND-100 with the MICROWORD engine (CpuND500UC +
//          CONT-STORE microcode) attached behind the 3022 via
//          AttachMicrowordCpu, and let the real OS drive the engine for the
//          first time. Until this milestone every mailbox reply in the test
//          suites was composed by a harness following the carved protocol
//          (SwapperAttemptTests / SwapperLoadRhythmTests); here SINTRAN
//          composes every word itself.
//
//   The engine attaches with an EMPTY control store, so gate 1 can only pass
//   if SINTRAN's own CS load (WA/BREAK/CNTCLK through the 5015, integration
//   doc section 5) actually delivers the microcode: the interface holds
//   STATUS bit 9 (5CLOST) up until the load + RETG5 micro-start, exactly like
//   the ROM-less 5401 store at power-on.
//
//   GATE 1: SINTRAN loads (SYSTEM)CONTROL-STORE:DATA through the 5015 into
//           the engine; the engine runs the real init path and parks in IDLE.
//   GATE 2: LOAD-SWAPPER / START-SWAPPER deliver and start the swapper via
//           the real load rhythm (14B RESIWR ... 22B/23B start) INTO the
//           engine, and the swapper reaches its first MON 377B announce.
//   GATE 3: the first real reply - SINTRAN's MICFU 24B write-back resumes the
//           engine; the captured activate-by-activate mailbox conversation is
//           the raw material for CARVE-ANSWER-REAL-SINTRAN-VS-HARNESS-REPLIES.
//
// Machine setup mirrors the functional-CPU track's boot harness line for line
// (Emulated.Tests\ND100\Nd100SintranNd500BootHarnessTests.cs: ND100Machine
// defaults = ND100CX/MMS2/FPP48/2MB, FX 0 / SMD 0 / HD 0 / ND500 0 / TERM
// 5-7, raw block-0 boot of BIGDISK0-L.IMG, app-like timing = wall-clock RTC +
// large sleep-free pump), with ONE difference: AttachMicrowordCpu instead of
// AttachRealCpu / the emulated servicer.
//
// LONG-RUNNING full-system boot - [Explicit]. Run with:
//   dotnet test RetroCore.CPU.ND500.Tests --filter "FullyQualifiedName~Nd500UCSintranBoot"
// The 75 MB SMD image is in the test data folder (NdHardDisks); the test fails with its name when it is absent.
// ============================================================================

using System.IO;                    // Path/File - the gate summary file, see GateLine
using System.Text;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;   // MachineEnvironment
using RetroCore.CPU.ND100;     // CpuND100 - the narrow PC hit counter (research item R1)
using RetroCore.CPU.ND500;     // CpuND500UCAdapter
using RetroCore.CPU.ND500.Servicer; // N5MessageOffsets (word names for the decode)
using RetroCore.Buses.NDBus;     // NDBusND500IF, NDBusRTC
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;                 // Numeric, Logger
using RetroCore.Machines.ND100;   // ND100Machine
using RetroCore.CPU.Microcode.ND500UC;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [NonParallelizable] // boots a full machine on wall-clock-paced RTC
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Microword")]
    [Explicit("Long-running full-system boot: starts SINTRAN III L from the BIGDISK0 disk image with the ND-500 microcode CPU")]
    public partial class Nd500UCSintranBootTests
    {
        // THE PACK. A SINTRAN L pack is only of use here with the ND-500 monitor on it and with the 144-bit microcode this
        // CPU runs: (SYSTEM)CONTROL-STORE:DATA of 147456 bytes (8192 words of 18 bytes). BIGDISK0-L.IMG has neither, so
        // @nd-500 answers NO SUCH FILE NAME. BIGDISK0-L-2026.IMG has the monitor, but a control store of 262144 bytes:
        // the 128-bit microcode of an ND-5800. BIGDISK0-L-CPUSTAT.IMG has both, and CPU-STAT for gate 5.

        // Same image + override convention as the functional-track harness.
        private static readonly string ImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L") ?? Path.Combine(TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L-CPUSTAT.IMG");

        // GATE 5 ONLY: the pack that carries the user program. By default the same pack as the other gates;
        // RETROCORE_BIGDISK0L_DOM names another one, for a program that is not on it.
        // (SYSTEM)CPU-STAT:DOM was written into this pack (38912 bytes, MD5 F2C379BABAA14042BA823EE33DCCF651, verified by
        // extracting it back out).
        private static readonly string DomImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L_DOM") ?? Path.Combine(TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L-CPUSTAT.IMG");

        /// <summary>The image THIS test wants. Gate 5 needs the pack that carries
        /// the user program; every other gate uses <see cref="ImagePath"/>. Chosen by
        /// test name because the fixture mounts the image in <see cref="Setup"/>,
        /// before the test body runs.</summary>
        private static string ImageForCurrentTest()
        {
            string name = TestContext.CurrentContext.Test.Name ?? string.Empty;
            return name.StartsWith("Gate5", StringComparison.Ordinal) ? DomImagePath
                : IsProgramTest ? ProgramImagePath : ImagePath;
        }

        private const char ESC = (char)0x1B;

        private ND100Machine _machine = null!;
        private NDBusND500IF _nd500if = null!;
        private CpuND500UCAdapter _adapter = null!;

        /// <summary>
        /// The REAL-CPU lane's bridge (ND500UC_BOOT_REALCPU=1), or null. Held so
        /// teardown can drop it and so a gate can tell which lane it is on:
        /// _adapter != null = microword engine, _bridge != null = functional
        /// CpuND500 with MON calls forwarded to the ND-100, both null = the
        /// pure C# servicer.
        /// </summary>
        private RetroCore.CPU.ND500.Servicer.Nd500CpuProcessBridge _bridge = null!;

        /// <summary>The REAL-CPU lane's CPU, held so the swapper window can be logged.</summary>
        private RetroCore.CPU.ND500.CpuND500 _realCpu = null!;

        /// <summary>
        /// Dump the functional CPU's state at a named point in the ND-500
        /// command sequence. This is the LOAD-SWAPPER comparison log: the same
        /// facts the microword lane prints from DumpEngineState, so the two
        /// lanes can be read side by side and the first divergence found.
        /// Safe to call on any lane - it prints nothing when there is no real CPU.
        /// </summary>
        /// <summary>
        /// Read a hex environment variable as a virtual address, with a fallback.
        /// Accepts an optional 0x prefix and tolerates surrounding spaces, because these
        /// are typed by hand into a shell between runs. An unparseable value returns the
        /// fallback rather than throwing - a diagnostic knob must never be able to fail a
        /// run that would otherwise have produced the measurement.
        /// </summary>
        private static uint ParseHexEnv(string name, uint fallback)
        {
            string raw = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string hex = raw.Trim();
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(2);
            return uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint parsed)
                ? parsed
                : fallback;
        }
        private void DumpRealCpuState(string label)
        {
            if (_realCpu == null)
            {
                return;
            }
            var r = _realCpu.regs;
            TestContext.Out.WriteLine(
                $"[realcpu {label}] stopMode={_realCpu.StopMode} P=0x{r.P:X8} B=0x{r.B:X8} "
                + $"R=0x{r.R:X8} L=0x{r.L:X8} LL=0x{r.LL:X8} HL=0x{r.HL:X8}");
        }

        /// <summary>
        /// THE THREE SWAPPER-WAKE GATES. Measured 2026-08-22: on the real-CPU
        /// lane LOAD-SWAPPER returns to N500: while the CPU retires ZERO
        /// instructions and stays parked at stopMode=WAIT. Exactly one of three
        /// things must be failing, and all three are already observable - this
        /// prints them together so ONE boot decides it instead of three guesses:
        ///
        ///   GATE 1  StartMessagesSeen - "how many 23B/25B start messages this
        ///           servicer has ENTERED the handler for. 0 means SINTRAN's
        ///           3START never reached the mailbox walk at all."
        ///   GATE 2  ResiwrLog.Count - InstallSwapperMapping() is gated on this
        ///           being > 0, so an empty log means the swapper image is never
        ///           mapped and the CPU would fetch unmapped memory.
        ///   GATE 3  RunThreadActive - the wake is
        ///           `if (cpu.RunThreadActive) cpu.WakeRunThread();`. If the
        ///           thread is not alive nothing ever drives the CPU and it
        ///           stays parked at WAIT forever, which is EXACTLY the measured
        ///           symptom (parked, P=0, no trap, no crash).
        ///
        /// Also prints the 21B register image, because the swapper's entry P
        /// arrives that way and an absent image would explain a start that goes
        /// nowhere.
        /// </summary>
        /// <summary>
        /// Hex-dump 32 bytes of the shared MPM window at an ND-500 PHYSICAL byte offset,
        /// read through the CPU's own physical path (the same routing the swapper's
        /// MMU-off reads use). Prints "EMPTY" verdicts for the two patterns that mean
        /// "nothing was ever written here" - 0x55 is the unmapped fill and 0xFF is the
        /// untouched-RAM pattern - so a wrong address guess is obvious at a glance
        /// instead of being read as data.
        /// </summary>
        private void DumpMpmWindow(string label, string what, uint physicalOffset)
        {
            if (_realCpu == null)
            {
                return;
            }
            var sb = new System.Text.StringBuilder();
            // THREE verdicts, not two (2026-08-24). This used to report anything that was
            // not the 0x55555555/0xFFFFFFFF fill as "HAS CONTENT", so an ALL-ZERO region -
            // which is the single most common way for a transfer to have not happened -
            // was announced as though the data had arrived. A diagnostic that says
            // "HAS CONTENT" over eight zero words does not just fail to help, it argues
            // against the truth. Zero is its own answer and gets its own word.
            bool allFill = true;
            bool allZero = true;
            for (int i = 0; i < 32; i += 4)
            {
                uint w = _realCpu.ReadPhysicalWord32ForDiagnostics(physicalOffset + (uint)i);
                if (w != 0x55555555 && w != 0xFFFFFFFF)
                {
                    allFill = false;
                }
                if (w != 0)
                {
                    allZero = false;
                }
                sb.Append(w.ToString("X8"));
                sb.Append(' ');
            }
            string verdict = allFill ? "-> NEVER WRITTEN (fill only)"
                : allZero ? "-> ALL ZERO (written blank, or never filled in)"
                : "-> HAS DATA";
            TestContext.Out.WriteLine(
                $"[gates {label}] MPM {what} @phys 0x{physicalOffset:X8}: {sb}{verdict}");
        }

        /// <summary>
        /// Dump N 32-bit words from a VIRTUAL address through the CPU's normal mapped
        /// path (the swapper's own view of its data segment), 8 words per line with the
        /// byte offset from the base so a documented halfword index can be located
        /// without counting. Used to read the SWMSG intake copy, which lives in the
        /// swapper's DSEG and is what the failing spine actually reads.
        /// </summary>
        private void DumpVirtualWords(string label, string what, uint baseVirtual, int wordCount)
        {
            if (_realCpu == null)
            {
                return;
            }
            uint savedWatch = _realCpu.WatchRecordAddress;
            _realCpu.WatchRecordAddress = 0;   // do not record our own diagnostic reads
            for (int i = 0; i < wordCount; i += 8)
            {
                var sb = new System.Text.StringBuilder();
                for (int j = 0; j < 8 && (i + j) < wordCount; j++)
                {
                    uint off = (uint)((i + j) * 4);
                    // NON-FAULTING, same reason as the DISCRIMINATOR read below:
                    // once the guest capability walk is live, an unmapped address
                    // raises a page fault and throws, killing the run this dump
                    // exists to observe. "--------" means NO TRANSLATION, which is
                    // a different fact from a word that reads as zero.
                    if (_realCpu.TryTranslateDataForInspection(baseVirtual + off, out uint wordPhys))
                    {
                        sb.Append(_realCpu.ReadPhysicalWord32ForDiagnostics(wordPhys).ToString("X8"));
                    }
                    else
                    {
                        sb.Append("--------");
                    }
                    sb.Append(' ');
                }
                TestContext.Out.WriteLine(
                    $"[gates {label}] {what} +0x{i * 4:X3} (hw {i * 2,3}): {sb}");
            }
            _realCpu.WatchRecordAddress = savedWatch;
        }

        private void DumpSwapperGates(string label)
        {
            if (_bridge == null)
            {
                return;
            }
            var sv = _nd500if.Servicer;
            ushort[] img = sv.ProcessZeroRegisterImage;
            TestContext.Out.WriteLine(
                $"[gates {label}] GATE1 StartMessagesSeen={sv.StartMessagesSeen} "
                + $"lastStartMicfu={System.Convert.ToString(sv.LastStartMicfu, 8)}B "
                + $"lastStartSwpInfo=0x{sv.LastStartSwpInfo:X8} "
                + $"lastStartMsgBase=0x{sv.LastStartMsgBase:X8}");
            TestContext.Out.WriteLine(
                $"[gates {label}] GATE2 ResiwrLog.Count={sv.ResiwrLog.Count}");
            // THE DISCRIMINATOR (2026-08-23). The swapper's failing sequence is
            //   0x08008781  r:=   $1000461014   ; ABSOLUTE -> R := memory[0x0802620C]
            //   0x08008787  dmof
            //   0x08008789  w1 := r.30          ; physical read at R + 0x18
            // and R measures ZERO, which collapses that read to physical 0x18
            // (page 0, never mappable) and returns the 0x55 fill.
            // 0xC4 is ABSOLUTE with NeedsMemoryRead (CpuND500.Fetch.cs), so R = 0
            // is consistent with BOTH a broken operand path AND a genuinely zero
            // memory cell. Reading the cell separates them, and nothing else does.
            if (_realCpu != null)
            {
                // Silence the recording watch for OUR OWN read - otherwise this
                // diagnostic shows up in the hit list as a phantom access and we
                // would be measuring the instrument.
                uint savedWatch = _realCpu.WatchRecordAddress;
                _realCpu.WatchRecordAddress = 0;
                // NON-FAULTING. ReadVirtualMemory32 goes through the real
                // translate path, so once the GUEST capability walk is live an
                // unmapped diagnostic address raises a page fault and throws a
                // CPUException - killing the run this code exists to observe.
                // MEASURED: with PSTP finally reaching the MMU, this line took
                // down Gate5R inside DumpSwapperGates. A diagnostic must never
                // perturb or crash its subject, so translate for inspection and
                // report "unmapped" as a value.
                // THE RUN-ONCE GUARD WORD [ND500_PROBE_D=<hex VA>, default 0x08000004].
                //
                // AUTOMAKE-500-C00 runs on this lane and prints NOTHING, where the same binary
                // on the nd500x C lane prints its banner with no input at all. Disassembled, its
                // entry region explains why (entry 0x08001305):
                //     08001312  w test $0x8000004        test a word in its own DATA
                //     08001318  if= go $0xA              IF ZERO ...
                //     08001322  call $0xF8000000,$0x0    ... MON 0B LEAVE - silent exit
                //     0800131A  w stz $0x8000004         otherwise CLEAR it
                //     08001320  go $0x8                  and run the real program
                // The DOM ships that word as 1, so it is a RUN-ONCE GUARD: non-zero means "not
                // yet run", zero means "already ran, leave quietly".
                //
                // WHY THIS IS WORTH A PERMANENT PROBE. A failed or unbacked read returns 0, and
                // 0 is ALSO a meaningful value the program acts on - so an initialised-data page
                // that never arrives is indistinguishable from a program that has already run,
                // and it exits without a word. That is the THIRD instance of this exact shape
                // tonight: CHAIN's zero link is the documented end-of-chain sentinel, and a zero
                // PST entry is both "no mapping" and "not paged in yet". A silent correct-looking
                // outcome is the worst failure mode there is, and only reading the cell separates
                // them.
                {
                    uint probeVa = 0x08000004;
                    string pv = Environment.GetEnvironmentVariable("ND500_PROBE_D");
                    if (!string.IsNullOrWhiteSpace(pv))
                        uint.TryParse(pv.Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out probeVa);
                    if (_realCpu.TryTranslateDataForInspection(probeVa, out uint probePhys))
                    {
                        uint w = _realCpu.ReadPhysicalWord32ForDiagnostics(probePhys);
                        GateLine($"[gates {label}] D-PROBE 0x{probeVa:X8} -> phys 0x{probePhys:X8} = 0x{w:X8}"
                            + (w == 0 ? "  <== ZERO: an unbacked page and a real zero look the same here" : ""));
                    }
                    else
                    {
                        GateLine($"[gates {label}] D-PROBE 0x{probeVa:X8} = <unmapped> (an absence, not a value)");
                    }
                }

                uint cell = 0;
                bool cellMapped = _realCpu.TryTranslateDataForInspection(0x0802620C, out uint cellPhys);
                if (cellMapped)
                {
                    cell = _realCpu.ReadPhysicalWord32ForDiagnostics(cellPhys);
                }
                _realCpu.WatchRecordAddress = savedWatch;
                if (!cellMapped)
                {
                    TestContext.Out.WriteLine(
                        $"[gates {label}] DISCRIMINATOR mem[0x0802620C]=<unmapped> "
                        + "(no translation for that VA yet - not a value, an absence)");
                }
                else
                TestContext.Out.WriteLine(
                    $"[gates {label}] DISCRIMINATOR mem[0x0802620C]=0x{cell:X8} "
                    + (cell == 0
                        ? "-> ZERO: the r:= is fine, the DSEG cell was never initialised (defect is UPSTREAM)"
                        : "-> NON-ZERO: the r:= / ABSOLUTE operand path failed to deliver it (defect is the DECODER)"));
            }
            // ── THE RIOM REPORT (2026-08-23). The swapper pulls its info block out of
            // ND-100 memory with a single RIOM, and the whole "Fatal error from Swapper"
            // chain hangs off whether that transfer landed. Measured backwards from the
            // fatal read, the chain is:
            //     RIOM writes ONE halfword of zero  ->  [0x08024144] = 0
            //  -> passed as the outgoing argument   ->  [0x08024374] = 0
            //  -> w move b.24,$1000461014           ->  [0x0802620C] = 0
            //  -> r:= that cell                     ->  R = 0
            //  -> dmof ; h1 := r.2 ; dmon           ->  physical [2] = the MPM fill
            // So the numbers that matter are the RIOM's own: the source operand as the
            // program gave it, the host byte it mapped to, the destination and the count.
            // LastRiomMappedByte is the one that tells a correct mapping apart from one
            // that reads never-written memory - print it rather than deriving it.
            // ── THE MONITOR-CALL EXCHANGE (2026-08-24). Measured at place-domain, the CPU
            // posts NO trap at all (TRAPS posted=0) while ND-500-MON prints "NOT KNOWN
            // TRAP at program address: 5 400B", and the swapper is demonstrably healthy -
            // RIOM count 3 -> 8, walking page tables physically, parked correctly at its
            // MON 377B. So the trap number ND-500-MON cannot name did NOT come from our
            // trap path; it came out of the message exchange. This log is what the swapper
            // asked and what SINTRAN wrote back, which is the only place that can say so.
            if (_bridge != null && _bridge.MonCallLog.Count > 0)
            {
                TestContext.Out.WriteLine($"[gates {label}] MON call exchange ({_bridge.MonCallLog.Count} entries):");
                for (int i = 0; i < _bridge.MonCallLog.Count; i++)
                {
                    TestContext.Out.WriteLine($"[gates {label}]   " + _bridge.MonCallLog[i]);
                }
            }
            else if (_bridge != null)
            {
                TestContext.Out.WriteLine($"[gates {label}] MON call exchange: EMPTY - no monitor call was recorded");
            }
            // WHERE THE START STATE COMES FROM, and where the context block is looked for.
            // A start that silently fell back to the 21B image looks exactly like one that read
            // the block; and a block read at the wrong address looks exactly like an empty one.
            // Both distinctions are the whole question, so the machine reports them.
            if (_bridge != null)
            {
                TestContext.Out.WriteLine($"[gates {label}] start source: {_bridge.LastStartSourceReport}");
            }
            if (_nd500if != null && _nd500if.Servicer != null)
            {
                // Did a 3WREG actually fill a block, and what is IN the block the start reads?
                // "fell back to the image" has two very different causes - no 3WREG ever wrote,
                // or it wrote somewhere else - and only these two lines separate them.
                TestContext.Out.WriteLine($"[gates {label}] {_nd500if.Servicer.LastRegisterBlockWriteReport}");
                TestContext.Out.WriteLine(
                    $"[gates {label}] message sequence ({_nd500if.Servicer.MessageLog.Count}):");
                for (int i = 0; i < _nd500if.Servicer.MessageLog.Count; i++)
                {
                    TestContext.Out.WriteLine($"[gates {label}]   #{i,-3} " + _nd500if.Servicer.MessageLog[i]);
                }
                for (int i = 0; i < _nd500if.Servicer.RegisterWriteLog.Count; i++)
                {
                    TestContext.Out.WriteLine($"[gates {label}]   " + _nd500if.Servicer.RegisterWriteLog[i]);
                }
                if (_nd500if.Servicer.LastStartContextAddress != 0 && _realCpu != null)
                {
                    var cb = new System.Text.StringBuilder();
                    for (uint o = 0; o < 16; o += 4)
                    {
                        cb.Append(_realCpu.ReadPhysicalWord32ForDiagnostics(
                            _nd500if.Servicer.LastStartContextAddress + o).ToString("X8"));
                        cb.Append(' ');
                    }
                    TestContext.Out.WriteLine(
                        $"[gates {label}] ctx block @0x{_nd500if.Servicer.LastStartContextAddress:X8} "
                        + $"P/L/B/R = {cb}");
                }
                TestContext.Out.WriteLine(
                    $"[gates {label}] ctx block: LastStartContextAddress=0x{_nd500if.Servicer.LastStartContextAddress:X8} "
                    + $"X5CPU={_nd500if.Servicer.LastStartX5Cpu} ContextBlockAreaBase=0x{_nd500if.Servicer.ContextBlockAreaBase:X8}");
                // And where the 44 physical 14B copies actually put the image - the copies that
                // are supposed to FILL that block. If none of them covers the address above, the
                // address is wrong; if they do and it still reads zero, the copy is.
                // SHOW THE TAIL, NOT THE HEAD. This used to print the FIRST 16 entries, so every
                // phase dumped the swapper's opening pages and looked byte-identical - which reads
                // as "no page images were written after load-swapper" when in fact the run phase
                // issued 88 more 14B copies that were never shown. Same first-N trap as the
                // MonCallLog ring: a window that cannot reach the event says nothing about it.
                int total = _nd500if.Servicer.ResiwrLog.Count;
                int firstShown = total > 16 ? total - 16 : 0;
                TestContext.Out.WriteLine($"[gates {label}]   RESIWR total={total}"
                    + (firstShown > 0 ? $" (showing last 16, {firstShown} earlier omitted)" : ""));
                for (int i = firstShown; i < total; i++)
                {
                    TestContext.Out.WriteLine(
                        $"[gates {label}]   RESIWR dest=0x{_nd500if.Servicer.ResiwrLog[i].destNd500:X8} "
                        + $"bytes={_nd500if.Servicer.ResiwrLog[i].nrbyt}");
                }
            }
            if (_realCpu != null)
            {
                TestContext.Out.WriteLine(
                    $"[gates {label}] RIOM count={_realCpu.RiomCount} "
                    + $"source=0x{_realCpu.LastRiomSource:X8} "
                    + $"-> mappedByte=0x{_realCpu.LastRiomMappedByte:X8} "
                    + $"dest=0x{_realCpu.LastRiomDest:X8} "
                    + $"halfwords={_realCpu.LastRiomHalfwords}");
                if (_realCpu.LastRiomDecode != null)
                {
                    string[] rlines = _realCpu.LastRiomDecode.Split((char)10);
                    for (int i = 0; i < rlines.Length; i++)
                    {
                        if (rlines[i].Length > 0)
                            TestContext.Out.WriteLine($"[gates {label}] RIOM  " + rlines[i].TrimEnd());
                    }
                }
            }
            // WHY THE CPU STOPPED. Measured at the domain's page fault, stopMode reads
            // "CRASHED, WAIT" BEFORE the first trap is even reported.
            //
            // The double fault is CONFIRMED, and an earlier "(none)" reading of it was a
            // measurement mistake, not a refutation: those dumps were taken at gates BEFORE
            // the run, where no trap had happened yet. Only the "after run" dump shows it.
            // Read the label on the line before believing the value.
            //
            // MEASURED after run:
            //   lastDoubleFault: PGF at PC=0x08000004 addr=0x080016C0 raised while already
            //                    dispatching a trap. THA=0x08001628
            //   lastStopReason:  FATAL TRAP: PGF - instruction fetch: address not present
            // and 0x08001628 + 4*46B == 0x080016C0 exactly - the fault is the TRAP VECTOR
            // read for trap 46B (page fault) landing on an unmapped page. Cause and fix:
            // the local-trap-enable gate in CpuND500.Trap.cs (microcode 011034-011037).
            //
            // LastStopReason / LastFaultingPC (RegistersBase) had recorded the stop all
            // along and nothing ever printed them, so six distinct stop causes were arriving
            // as one undifferentiated "CRASHED".
            if (_realCpu != null)
            {
                TestContext.Out.WriteLine(
                    $"[gates {label}] lastDoubleFault: {_realCpu.LastDoubleFault ?? "(none)"}");
                TestContext.Out.WriteLine(
                    $"[gates {label}] lastPageFault:   {_realCpu.LastPageFault ?? "(none)"}");
                string stopReason = _realCpu.LastStopReason;
                TestContext.Out.WriteLine(
                    $"[gates {label}] lastStopReason:  "
                    + (string.IsNullOrEmpty(stopReason) ? "(none)" : stopReason));
                TestContext.Out.WriteLine(
                    $"[gates {label}] lastFaultingPC:  0x{_realCpu.LastFaultingPC:X8}");
            }
            if (_realCpu != null && _realCpu.DataValueTriggerPc != 0)
            {
                TestContext.Out.WriteLine(
                    $"[gates {label}] FILL PRODUCER: {_realCpu.DataValueTriggerWidth}-byte read "
                    + "returning the unmapped fill at "
                    + $"VA=0x{_realCpu.DataValueTriggerVirtualAddress:X8} "
                    + $"PHYS=0x{_realCpu.DataValueTriggerPhysicalAddress:X8} "
                    + $"asked by P=0x{_realCpu.DataValueTriggerPc:X8} "
                    + $"(traceFrozen={_realCpu.TraceFrozen})");
            }
            // ── THE WATCH LIST (2026-08-23). Every read and write that covered
            // 0x0802620C, oldest first, with the P that asked for it. This is the
            // ONLY thing that separates the two remaining readings of the failure:
            //   * a write IS attempted -> the value or the ordering is wrong, and
            //     the printed P names the exact store to go and read.
            //   * NO write at all, only the failing read -> the init code that
            //     fills the cell never ran, and the branch that skipped it is the
            //     defect. SWPINFO was 0x00210718 (non-zero = started WITH work),
            //     so a "different work" path skipping init is the first suspect.
            // Nine theories about this cell were burned by inferring from a ring
            // buffer. This prints the accesses instead of reasoning about them.
            if (_realCpu != null)
            {
                TestContext.Out.WriteLine(
                    $"[gates {label}] WATCH 0x{_realCpu.WatchRecordAddress:X8}: "
                    + $"{_realCpu.WatchHitCount} hit(s) held, {_realCpu.WatchHitsDropped} dropped");
                for (int i = 0; i < _realCpu.WatchHitCount; i++)
                {
                    var h = _realCpu.GetWatchHit(i);
                    TestContext.Out.WriteLine(
                        $"[gates {label}]   #{i} {(h.IsWrite ? "WRITE" : "read ")} "
                        + $"{h.Span}B at VA=0x{h.VirtualAddress:X8} "
                        + (h.IsWrite ? $"value=0x{h.Value:X} " : "")
                        + $"P=0x{h.Pc:X8} B=0x{h.B:X8}");
                }
                if (_realCpu.WatchHitCount == 0)
                {
                    TestContext.Out.WriteLine(
                        $"[gates {label}]   -> the cell was NEVER touched by the CPU at all "
                        + "(not even the failing read) - check the watch address and the lane");
                }
            }
            // ── IS THE MEMORY ACTUALLY SHARED? (2026-08-23) ──────────────────
            // The ND-5000 lane attaches its CPU with an EXPLICIT MPM
            // (DebugCommands.Devices.cs: 16MB local bus + mpmStart 0x00420000 +
            // mpmSize 8MB, "the real swapper needs megabytes"). This lane calls
            // AttachRealCpu with a private GenericMachineMemory and names no MPM.
            // If _mpmMemory ends up null, every MMU-off physical read the swapper
            // makes lands in that private array - which the ND-100 never wrote -
            // and returns the unmapped fill. Print it; do not reason about it.
            if (_realCpu != null)
            {
                TestContext.Out.WriteLine(
                    $"[gates {label}] SHARED MEM: MpmAttached={_realCpu.MpmAttached} "
                    + $"size={_realCpu.MpmAttachedSize} (0x{_realCpu.MpmAttachedSize:X}) "
                    + $"nd100Start=0x{_realCpu.MpmAttachedStartAddress:X8}");
                // The exact read that fails: physical 0x18, the address R+0x18
                // collapses to when R is zero. Shared -> real bytes; private -> fill.
                TestContext.Out.WriteLine(
                    $"[gates {label}] SHARED MEM: phys[0x00]=0x{_realCpu.ReadPhysicalWord32ForDiagnostics(0x00):X8} "
                    + $"phys[0x18]=0x{_realCpu.ReadPhysicalWord32ForDiagnostics(0x18):X8} "
                    + $"phys[0xE30]=0x{_realCpu.ReadPhysicalWord32ForDiagnostics(0xE30):X8}");
                // PORT A vs PORT B on the SAME offsets. One dual-ported RAM must
                // answer identically from both sides. Port B answered 0x55 fill at
                // 0x00/0x18 but the 0xFF out-of-range sentinel at 0xE30, and those
                // two cannot both be true of one healthy 8MB window - so ask the
                // ND-100 side the same question instead of theorising about it.
                var ram = _nd500if.DeviceRAM;
                TestContext.Out.WriteLine(
                    $"[gates {label}] SHARED MEM: ifStart=0x{_nd500if.SharedMemoryStart:X8} "
                    + $"ifSize=0x{_nd500if.SharedMemorySize:X} "
                    + $"deviceRam={(ram == null ? "NULL" : $"start=0x{ram.StartAddress:X8} size=0x{ram.Size:X}")}");
                TestContext.Out.WriteLine(
                    $"[gates {label}] SHARED MEM: portA word[0x00]=0x{_nd500if.ReadSharedMemoryWord(0x00):X4} "
                    + $"word[0x18]=0x{_nd500if.ReadSharedMemoryWord(0x18):X4} "
                    + $"word[0xE30]=0x{_nd500if.ReadSharedMemoryWord(0xE30):X4} "
                    + $"word[0xD30]=0x{_nd500if.ReadSharedMemoryWord(0xD30):X4}");

                // ── WHICH ADDRESS IS SWPINFO? (2026-08-23) ───────────────────
                // The servicer's own comment says a real SWPINFO is an MPM BYTE
                // OFFSET ("0x00008E30 = the message at byte 0x00428E30"). The value
                // we measure is 0x00210718, which instead has the shape of an
                // ND-100 WORD address: x2 = byte 0x00420E30 = MPM offset 0xE30,
                // exactly 0x100 above the message at 0xD30 - one 256-byte block.
                // Both readings are defensible from the code, so DUMP BOTH and let
                // the bytes decide which one holds a structure. Empty = wrong guess.
                DumpMpmWindow(label, "SWPINFO-as-byte-offset", 0x00210718);
                // WHAT THE DISC ACTUALLY DID. The transfer log carries position, word count and
            // CORE ADDRESS per transfer; the core address is the half that says where a read
            // landed, which no amount of probing candidate memory can recover.
            var smdDev = _smd as RetroCore.Buses.NDBus.NDBusDeviceBase;
            if (smdDev != null)
            {
                TestContext.Out.WriteLine(
                    $"[gates {label}] SMD transfers performed={smdDev.TransfersPerformed} "
                    + $"(log holds {smdDev.TransferLog.Count})");
                int first = smdDev.TransferLog.Count > 12 ? smdDev.TransferLog.Count - 12 : 0;
                for (int i = first; i < smdDev.TransferLog.Count; i++)
                {
                    TestContext.Out.WriteLine($"[gates {label}]   SMD " + smdDev.TransferLog[i]);
                }
            }
            // THE DOMAIN TRANSFER TARGET, at EVERY gate - so the dump carries its own
            // BEFORE and AFTER. 0x0026B000 is arg[4] of the 7-argument MON 377B that reads
            // as the domain's disk transfer (fn 2, 10 pages, block 0x11048, unit 2).
            //
            // A single after-the-fact reading cannot answer the question. Measured, this
            // region reads all-zero after place-domain - but unwritten memory in this
            // harness is NOT uniformly one value (phys[0x00] read 0x55555555 while
            // phys[0xE30] read 0xFFFFFFFF), so all-zero alone cannot tell "the transfer
            // wrote blanks" from "nothing ever touched it". Printing the same words at
            // every gate turns that into a comparison instead of a guess.
            //
            // BOTH address readings, never one: tonight's RIOM defect was exactly an
            // ND-100 word address used unchanged as an ND-500 physical one, and the
            // SWPINFO pair above is what made it obvious the moment it was looked at.
            //   as an ND-500 physical address : 0x0026B000
            //   as an ND-100 WORD address     : 0x26B000*2 - 0x420000 = 0x000B6000
            DumpMpmWindow(label, "domain target as ND-500 phys", 0x0026B000);
            DumpMpmWindow(label, "domain target as ND-100 word", 0x000B6000);
            DumpMpmWindow(label, "SWPINFO-as-word-addr  ", 0x00000E30);
                DumpMpmWindow(label, "message base (MsgBase)", 0x00000D30);

                // ── THE SWMSG INTAKE COPY (2026-08-23) ───────────────────────
                // CARVE-ANSWER-N5SWAP-FN5-SWAP-IN-2026-08-17.md documents THIS
                // routine: "Sub 1000103415 (the DESCRIPTOR-BLOCK UNPACK) takes the
                // SWMSG hw-68/69 word = a PHYSICAL address (the spine reads it via
                // r := b.24; w1 := r.210 = intake+136)". hw 68 is HSWPI (0o104), the
                // SWPINFO field. The same doc places the SWMSG intake table at
                // 0x0802403C, 138 halfwords.
                //
                // So the swapper reads SWPINFO out of its LOCAL COPY of the message,
                // not out of the MPM. The MPM message has SWPINFO=0x00210718 and the
                // swapper gets 0, so the question is whether the copy carries the
                // field at all. Dump the intake table and the exact word the spine
                // reads (R was measured at 0x080240BC, so intake+136 = 0x08024144).
                DumpVirtualWords(label, "SWMSG intake @0x0802403C", 0x0802403C, 24);
                DumpVirtualWords(label, "spine base   @0x080240BC", 0x080240BC, 16);
            }
            TestContext.Out.WriteLine(
                $"[gates {label}] GATE3 RunThreadActive={(_realCpu != null && _realCpu.RunThreadActive)}");
            TestContext.Out.WriteLine(
                $"[gates {label}] TRAPS posted={sv.TrapStopsPosted} "
                + $"lastTrapNo={System.Convert.ToString(sv.LastTrapNumber, 8)}B "
                + $"lastTrapPc=0x{sv.LastTrapPc:X8} lastTrapAddr=0x{sv.LastTrapAddress:X8}");
            TestContext.Out.WriteLine(
                $"[gates {label}] swapper map: {_bridge.LastSwapperMapReport ?? "(none)"}");
            // The GUEST segment-table install is what decides whether translation
            // walks SINTRAN's own PST or falls back to the emulator shadow map
            // (which covers segment 1 only, so a segment-0 access reads raw MPM).
            TestContext.Out.WriteLine(
                $"[gates {label}] guest PST: {_bridge.LastGuestPstReport ?? "(none)"}");
            // Let the MMU state WHAT IT DECIDED rather than inferring it from a
            // failing access: which capabilities it can see, through which PS and
            // PSTP. A segment missing from this dump is a segment the walk cannot
            // translate, which is the difference between "guest table configured"
            // and "guest table actually used".
            if (_realCpu != null)
            {
                foreach (string line in (_realCpu.DumpCapabilityTables() ?? string.Empty)
                             .Split(new[] { (char)10 }, System.StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.Length != 0)
                    {
                        TestContext.Out.WriteLine($"[gates {label}] cap: {line.TrimEnd()}");
                    }
                }
            }
            TestContext.Out.WriteLine(
                $"[gates {label}] 21B image: "
                + (img == null
                    ? "NULL - no register image stashed"
                    : $"{img.Length} halfwords ({img.Length / 2} registers), firstReg="
                      + $"{sv.ProcessZeroFirstRegister?.ToString() ?? "null"}"));

            // ── THE RAW 21B IMAGE, register by register (2026-08-23). MEASURED:
            // the swapper's FIRST retired instruction already has I1 (= register
            // index 4) holding 0x55555555, the unmapped-memory fill, before any
            // memory access - so the bad value arrives WITH the register image,
            // not from a read. Printing the image decides between two causes
            // that no amount of reasoning can separate:
            //   * halfwords 8/9 really are 0x5555 0x5555 -> SINTRAN sent fill,
            //     so we are DMAing the image from the wrong ND-100 address.
            //   * they are sensible -> our DECODE is wrong (wrong halfword
            //     order, or a misalignment part-way through the image).
            // The second is the better fit for what the trace shows: P, B and L
            // look plausible while I1 and R do not, which is the signature of a
            // decode that goes off the rails after the first few registers
            // rather than of a wholesale bad address. Also note the image is 44
            // registers while ApplyRegisterBlockValue maps only indices 0..36.
            // Names are the 0-based ND-500 register-block order documented on
            // StartProcessFromRegisterImage.
            if (img != null)
            {
                string[] regNames =
                {
                    "P", "L", "B", "R", "I1", "I2", "I3", "I4",
                    "A1", "A2", "A3", "A4", "E1", "E2", "E3", "E4",
                    "ST1", "ST2", "PS", "TOS", "LL", "HL", "THA", "CED", "CAD",
                    "mic1", "mic2", "mic3", "mic4",
                    "OTE1", "OTE2", "CTE1", "CTE2", "MTE1", "MTE2", "TEMM1", "TEMM2",
                };
                ushort first = sv.ProcessZeroFirstRegister ?? 0;
                int regs = img.Length / 2;
                for (int i = 0; i < regs; i++)
                {
                    int regNum = first + i;
                    uint hiFirst = ((uint)img[i * 2] << 16) | img[i * 2 + 1];
                    uint loFirst = ((uint)img[i * 2 + 1] << 16) | img[i * 2];
                    string name = regNum >= 0 && regNum < regNames.Length
                        ? regNames[regNum]
                        : "(unmapped idx)";
                    TestContext.Out.WriteLine(
                        $"    21B[{i,2}] reg{regNum,2} {name,-6} hw=({img[i * 2]:X4} {img[i * 2 + 1]:X4}) "
                        + $"hiFirst=0x{hiFirst:X8} loFirst=0x{loFirst:X8}");
                }
            }
        }

        /// <summary>
        /// Dump the functional CPU's retired-instruction ring. This is the part
        /// the microword lane cannot give (it traces MICROwords) and the part
        /// that names WHERE the swapper died - the last instruction it retired
        /// before SINTRAN reported "Fatal error from Swapper".
        /// </summary>
        private void DumpRealCpuTrace(string label)
        {
            if (_realCpu == null)
            {
                return;
            }
            string dump = _realCpu.DumpInstructionTrace();
            // FIRST APPEARANCE OF THE 0x55 UNMAPPED FILL. The ring records R and
            // W1 per retired instruction, so the machine can name the instruction
            // where fill first enters a register - no product-code watch needed.
            // A 4000-entry ring was too small: W1 already held 0x55555555 at the
            // oldest entry, i.e. the fill arrived BEFORE the window.
            string[] lines = dump.Split('\n');
            int shown = 0;
            for (int i = 0; i < lines.Length && shown < 6; i++)
            {
                if (lines[i].Contains("55555555"))
                {
                    if (shown == 0)
                    {
                        TestContext.Out.WriteLine($"----- [realcpu {label}] FIRST 0x55555555 in the trace -----");
                        if (i > 0) TestContext.Out.WriteLine("  prev: " + lines[i - 1].TrimEnd());
                    }
                    TestContext.Out.WriteLine("  HIT : " + lines[i].TrimEnd());
                    shown++;
                }
            }
            if (shown == 0)
            {
                TestContext.Out.WriteLine($"----- [realcpu {label}] no 0x55555555 anywhere in the trace -----");
            }
            TestContext.Out.WriteLine($"----- [realcpu {label}] retired-instruction trace -----");
            TestContext.Out.WriteLine(dump);

            // ── THE DATA-READ TRAIL (see CpuND500.ReadTrail.cs). Two views, because
            // the whole 4000-entry ring twice over is noise:
            //   1. every read taken with the data MMU OFF - those are the raw physical
            //      accesses, and on this machine a raw access reads the MPM fill and
            //      looks exactly like corruption. This is the list that says whether
            //      the swapper is asking for something it has no capability for, or
            //      the MMU is off when it should be on.
            //   2. the tail, which ends ON the frozen event.
            // ── UNCAUGHT PROTECTION FAULTS (CpuND500.Memory.cs). A translation that
            // reported failure WITHOUT the trap being dispatched returns zero to the
            // executing instruction, which then stores that zero as if it were data.
            // This one line separates "the cell holds zero" from "the read never
            // happened" - a distinction no instruction trace can make, because both
            // look like a successful load of the value 0.
            TestContext.Out.WriteLine(
                $"----- [realcpu {label}] uncaught protection faults = {_realCpu.UncaughtProtectionFaults}"
                + (_realCpu.UncaughtProtectionFaults == 0
                    ? " (every fault this run was dispatched properly)"
                    : $" last VA=0x{_realCpu.LastUncaughtProtectionVirtual:X8} at P=0x{_realCpu.LastUncaughtProtectionPc:X8}"));

            // ── DEMAND-SEGMENT TRAIL. Prints its two counters even when the ring is empty,
            // so "no events" is reported as a measurement rather than as silence.
            TestContext.Out.WriteLine($"----- [realcpu {label}] demand-segment trail -----");
            TestContext.Out.Write(_realCpu.DumpDemandTrail());
            // Does anything ever ASK for a PGU/WIP bit? They live in emulator-local BitArrays,
            // which is fine only if the RPGU/RWIP/ZPGU/ZWIP instructions are how they are read.
            // A zero here during a run where the swapper is plainly evicting pages means the
            // swapper is not consulting them at all.
            TestContext.Out.WriteLine($"----- [realcpu {label}] PGU/WIP bit queries = {_realCpu.PguWipBitQueries}");
            for (int pw = 0; pw < _realCpu.PguWipLog.Count; pw++)
                TestContext.Out.WriteLine("    " + _realCpu.PguWipLog[pw]);

            string trail = _realCpu.DumpReadTrail();
            string[] tlines = trail.Split((char)10);
            int offCount = 0;
            for (int i = 0; i < tlines.Length; i++)
            {
                if (!tlines[i].Contains("MMU-OFF")) continue;
                if (offCount == 0)
                    TestContext.Out.WriteLine($"----- [realcpu {label}] data reads taken with the MMU OFF -----");
                if (offCount < 40) TestContext.Out.WriteLine("  " + tlines[i].TrimEnd());
                offCount++;
            }
            if (offCount == 0)
            {
                TestContext.Out.WriteLine($"----- [realcpu {label}] every recorded data read was translated (MMU on) -----");
            }
            else if (offCount > 40)
            {
                TestContext.Out.WriteLine($"  ... and {offCount - 40} more MMU-OFF reads not shown");
            }
            TestContext.Out.WriteLine($"----- [realcpu {label}] data-access trail, last 400 -----");
            int firstShown = tlines.Length > 400 ? tlines.Length - 400 : 0;
            for (int i = firstShown; i < tlines.Length; i++)
            {
                if (tlines[i].Length > 0) TestContext.Out.WriteLine(tlines[i].TrimEnd());
            }
        }

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private object _smd;                        // the SMD disc controller, for its transfer log
        private int _bootAddress;
        private bool _pumpedOnce;
        private int _batchCycles;
        private string _imagePath = string.Empty;   // the pack THIS test mounted (see ImageForCurrentTest)

        [SetUp]
        public void Setup()
        {
            _imagePath = ImageForCurrentTest();
            if (!File.Exists(_imagePath))
                Assert.Fail($"SINTRAN SMD image not found at '{_imagePath}'. " + TestDataFiles.ClosingSentence);

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            // ND100Machine defaults == the known-good interactive boot config
            // (ND100CX / MMS2 / FPP48 / 2 MB - see the functional harness).
            _machine = new ND100Machine(MachineEnvironment.Test);
            _machine.CreateAndRegisterDevice("FX", 0);
            // Keep the SMD controller: NDBusDeviceBase already records EVERY disc transfer
            // with position, word count and core address, and nothing has ever surfaced it.
            // place-domain has to read (SYSTEM)CPU-STAT:DOM - 19 pages, VERIFIED present and
            // 57% non-zero on BIGDISK0-L-CPUSTAT.IMG - so either that read happens and the
            // log names the core address it went to, or it never happens at all. Probing
            // candidate memory addresses cannot tell those apart; this can.
            _smd = _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);
            _nd500if = (NDBusND500IF)_machine.CreateAndRegisterDevice("ND500", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("TERM", 7);

            // THE MILESTONE-16 ATTACH: the microword engine behind the 3022.
            // The control store is PRELOADED with CONT-STORE-10611. MEASURED
            // (three failed runs 2026-08-17): attaching with an EMPTY store
            // leaves every boot-time/SET-AVAILABLE probe unanswered (the
            // servicer is inert in adapter mode and an empty store cannot
            // run), and SINTRAN then keeps the ND-500 unavailable - @nd-500
            // answers '"ND-500" NO SUCH FILE NAME' (the same symptom the D4
            // harness documents for a machine without SET-AVAILABLE). With
            // the store preloaded the REAL microcode answers from power-on;
            // whether SINTRAN still pushes its own (SYSTEM)CONTROL-STORE:DATA
            // through the 5015 (and the RETG5 sync then replaces the engine
            // image) is measured by gate 1 below, not assumed.
            // DISCRIMINATOR (ND500UC_BOOT_SERVICER=1): skip the adapter attach
            // and boot in pure servicer mode - the exact configuration of the
            // known-good July captures. If @nd-500 fails in THIS mode too, the
            // pack/image (rewritten 2026-08-03) or machine environment is what
            // changed, not the microword attach.
            // ── THIRD MODE (ND500UC_BOOT_REALCPU=1, added 2026-08-22 at
            // Ronny's direction): the FUNCTIONAL CpuND500 behind this same
            // 3022, with its monitor calls forwarded to the REAL SINTRAN on
            // the ND-100 exactly as the microcode does it - NOT the C#
            // SintranEmulation layer.
            //
            // AttachRealCpu builds the Nd500CpuProcessBridge, whose constructor
            // sets servicer.ProcessHost = bridge AND cpu.MonitorCallSink =
            // bridge; per the bridge header, "Attaching the sink is what
            // disables the emulated SINTRAN MON layer" (mode policy
            // 2026-07-17). So on this lane a MON call leaves the CPU as a
            // segment-31 CALLG, is answered into the process's OWN activation
            // message as a MOCALL stop record, and real SINTRAN services it
            // over the 5MPM mailbox.
            //
            // WHY IT IS WORTH A BOOT: everything on the ND-100 side stays real
            // - SINTRAN, the 3022/5015, the mailbox, the swapper, the domain
            // load, the monitor calls - and ONLY the ND-500 CPU changes. If
            // cpu-stat completes here but not on the microword engine, the
            // fault is isolated to the microword CPU and provably not to the
            // interface, the swapper, the domain load or the MON path.
            //
            // No control store is loaded on this lane: the functional CPU has
            // no microcode and no dispatch map at all, so it also sidesteps
            // every one of the 691 reconstructed map rows. SINTRAN's own
            // control-store download still happens - the servicer answers it,
            // exactly as in the known-good July captures (SERVICER mode).
            //
            // The CPU's constructor memory is its own private array; the SHARED
            // 5MPM window is wired separately by AttachCpu (SetMpmMemory), the
            // same split Nd500CpuR2WiringTests uses.
            //
            // THREADING IS THE OPEN RISK, recorded rather than assumed:
            // AttachRealCpu defaults to startRunThread:true, so the ND-500 runs
            // on its own thread while this harness pumps the ND-100 - whereas
            // the microword adapter runs SYNCHRONOUSLY on the IOX thread. The
            // bridge header says tests should use the non-threaded
            // deterministic mode and drive RunUntilStop themselves. The
            // threaded form is the documented R2 PRODUCTION shape and is what a
            // real two-CPU machine does, so it is what gets measured first; if
            // results vary run to run, that is the first thing to change.
            if (Environment.GetEnvironmentVariable("ND500UC_BOOT_REALCPU") == "1")
            {
                _adapter = null!;
                var realCpu = new RetroCore.CPU.ND500.CpuND500(
                    new RetroCore.CPU.ND500.Registers(),
                    new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 4 * 1024 * 1024 - 1, "RAM").Build());
                _bridge = _nd500if.AttachRealCpu(realCpu);
                _realCpu = realCpu;
                // The LOAD-SWAPPER comparison log. 4000 retired instructions is
                // enough to cover the swapper's whole start-up on this lane -
                // it dies early, and a ring that wraps would hide the beginning,
                // which is exactly where the divergence from the microword lane
                // is expected to be.
                // PROVEN DEPTH, not a big one. CpuND500.TraceFreezeAtAddress's own
                // remarks warn that "a large ring destabilised this harness", and a
                // 400000-entry ring ALSO saturated - reporting its oldest surviving
                // entry as if it were the first instruction, which produced a wrong
                // conclusion twice. Use a small ring plus a TRIGGER so the ring ends
                // exactly where the interesting thing happens.
                _realCpu.InstructionTraceDepth = 4000;
                // ARM THE TRIGGER [ND500_TRACE_FREEZE=<hex address>]. The ring above was armed
                // but NOTHING EVER SET TraceFreezeAtAddress in this fixture, so it just wrapped and
                // held the last 4000 instructions before whatever gate dumped it - not the ones
                // before the interesting event. The comment right above says the intent plainly:
                // "use a small ring plus a TRIGGER so the ring ends exactly where the interesting
                // thing happens". Without the trigger the small ring is the WORST of both - too
                // short to hold the run, and not aimed at anything.
                // For NC-A06 set it to 0802BD1C, the DIV4 that divides by a zero register.
                string tf = Environment.GetEnvironmentVariable("ND500_TRACE_FREEZE");
                if (!string.IsNullOrWhiteSpace(tf)
                    && uint.TryParse(tf.Trim().Replace("0x", "").Replace("0X", ""),
                        System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint tfa))
                {
                    _realCpu.TraceFreezeAtAddress = tfa;
                    TestContext.Out.WriteLine($"[gate5R] TRACE FREEZE armed at 0x{tfa:X8}");
                }

                // FREEZE ON A TRAP CONDITION [ND500_TRACE_FREEZE_TRAP=DZ|STO|PGF|...].
                // Prefer this over the address form whenever the address runs MORE THAN ONCE.
                // NC-A06 proved why: freezing at the DIV4 address caught a pass where W2 held a
                // good heap pointer, because only ONE of many executions divides by zero. The ring
                // was honest about the wrong execution, which reads as a contradiction in the
                // machine instead of a mis-aimed probe.
                string tft = Environment.GetEnvironmentVariable("ND500_TRACE_FREEZE_TRAP");
                if (!string.IsNullOrWhiteSpace(tft)
                    && Enum.TryParse<RetroCore.CPU.ND500.CpuND500.TrapCondition>(
                        tft.Trim(), true, out var tfc))
                {
                    _realCpu.FreezeTraceOnTrap = tfc;
                    TestContext.Out.WriteLine($"[gate5R] TRACE FREEZE armed on trap {tfc}");
                }

                // WATCHPOINT [ND500_WATCH_ADDR=<hex>], paired with ND500_WATCH_LOG for the file.
                // CpuND500.WatchRecordAddress existed and this fixture only ever set it to ZERO
                // (to silence its own diagnostic reads) - nothing ever ARMED it, so the watch
                // could never fire on this lane. Fifth instrument this session found built and
                // unwired.
                // WHY A WATCH AND NOT MORE READING: "why is this cell zero" is a question about
                // STORES, and the instruction ring carries no operand addresses at all, so it can
                // never answer it. NC-A06 reads [W1+0x16] inside a fresh GETB heap block at
                // 0x10002000 and gets 0; the watch says whether anything ever WROTE there.
                string wa = Environment.GetEnvironmentVariable("ND500_WATCH_ADDR");
                if (!string.IsNullOrWhiteSpace(wa)
                    && uint.TryParse(wa.Trim().Replace("0x", "").Replace("0X", ""),
                        System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint waa))
                {
                    _realCpu.WatchRecordAddress = waa;
                    TestContext.Out.WriteLine($"[gate5R] WATCH armed at 0x{waa:X8}");
                }

                // OPERAND PROBE [ND500_OPERAND_PROBE=<hex,hex,...>] -> the same ND500_WATCH_LOG file.
                // Ask the DECODER what an operand resolves to instead of reading the range table and
                // working it out by hand; the hand method was measured wrong today.
                string opp = Environment.GetEnvironmentVariable("ND500_OPERAND_PROBE");
                if (!string.IsNullOrWhiteSpace(opp))
                {
                    string[] parts = opp.Split(new char[] { (char)44 });
                    var list = new System.Collections.Generic.List<uint>();
                    for (int pi = 0; pi < parts.Length; pi++)
                    {
                        string t = parts[pi].Trim().Replace("0x", "").Replace("0X", "");
                        if (t.Length == 0) continue;
                        if (uint.TryParse(t, System.Globalization.NumberStyles.HexNumber,
                                System.Globalization.CultureInfo.InvariantCulture, out uint pv))
                            list.Add(pv);
                    }
                    if (list.Count > 0)
                    {
                        _realCpu.OperandProbeAddresses = list.ToArray();
                        TestContext.Out.WriteLine($"[gate5R] OPERAND PROBE armed on {list.Count} address(es)");
                    }
                }
                // FRAME PROBE, armed from ND500_FRAMEPROBE (a comma-separated
                // address list). Without this call _frameProbeAddresses stays null
                // and the probe never fires in this lane - the helper existed since
                // the 5SWAP hunt but was only wired into the microword lane.
                // WHY IT IS NEEDED HERE (2026-08-25): the swapper has NINE sites that
                // load error 0o2067 into w1 and return with K set. Which one fires
                // cannot be settled by reading the table state around them - three
                // separate shortlists derived that way were each refuted by
                // measurement. Naming the PC that actually executes is the only
                // answer that is not an inference.
                _realCpu.ConfigureFrameProbeFromEnvironment();

                // THE UNCAPPED MON TRAIL. MonCallLog is a 400-entry ring and this run services
                // over a thousand page faults, so the in-test dump is a tail by construction.
                // ND500_MONLOG=<path> streams EVERY call and EVERY answer to a file instead,
                // including the printable rendering of each operand - which is where cpu-stat's
                // report shows up if the terminal path never gets it.
                _bridge?.OpenMonLogFromEnvironment();
                // Name the producer of the 0x55 unmapped fill: freeze on the first
                // 32-bit data read that RETURNS it, recording the virtual address,
                // the physical address it resolved to, and the P that asked.
                _realCpu.TraceFreezeOnDataValue = 0x55555555;
                // ...and on the HALFWORD form of the same fill. The 32-bit trigger
                // named P=0x0800878B, but the retired trace shows W1 already holding
                // 0x00005555 at P=0x08008725 - fifty instructions earlier. A 32-bit
                // trigger reports the first read WIDE enough to match, not the first
                // read that brought the fill in, so on its own it names the wrong
                // instruction. DataValueTriggerWidth says which one actually fired.
                _realCpu.TraceFreezeOnDataValue16 = 0x5555;
                // THE DATA-READ TRAIL (see CpuND500.ReadTrail.cs). The instruction
                // trace records what RETIRED - P, opcode, B, R, W1 - and nothing about
                // operand addresses, so every question of the form "where did that
                // value come from" has so far cost a fresh 5-minute boot. This records
                // the effective address, the physical address, the width, the value and
                // whether the data MMU was on, for every data READ AND WRITE, and
                // freezes with the instruction trace. Writes are what say whether a
                // parameter that reads back zero was ever stored at all, so recording
                // only reads leaves the decisive half of the question unanswered.
                // 8000 entries because each instruction can now contribute both a load
                // and a store, and the window must still reach back past the CALL that
                // set the argument up.
                _realCpu.ReadTrailDepth = 8000;

                // ── DEMAND-SEGMENT LIFETIME TRAIL [ND500_DEMANDTRAIL_SEG=<decimal>].
                // Lifetime events are rare - a few per segment for a whole run - so 512 slots
                // reach back across an entire boot without a window. Defaults to segment 2,
                // which is where NC-A06 dies and which its DOM does not ship a capability for.
                // Set to -1 to record every segment.
                _realCpu.DemandTrailDepth = 512;
                string dseg = Environment.GetEnvironmentVariable("ND500_DEMANDTRAIL_SEG");
                int dsegNum = 2;
                if (!string.IsNullOrWhiteSpace(dseg) && int.TryParse(dseg.Trim(), out int dsegParsed))
                    dsegNum = dsegParsed;
                _realCpu.DemandTrailSegment = dsegNum;
                TestContext.Out.WriteLine($"[setup] demand-segment trail on segment {dsegNum} (ND500_DEMANDTRAIL_SEG, default 2)");
                // ── THE TRAIL WINDOW [ND500_READTRAIL_MIN / _MAX, hex VAs].
                // The ring above is the right SHAPE and was useless anyway: 8000 entries
                // unfiltered covers a few thousand instructions of a boot that runs tens of
                // thousands, so by the time an event freezes it, the accesses that explain
                // the event have long since rolled out the back. CpuND500.ReadTrail.cs has
                // always had these two filters; nothing ever set them. Narrow the ring to the
                // cells under investigation and the SAME 8000 entries reach back across the
                // whole run instead of the last instant of it.
                // Both are virtual addresses. MIN defaults to 0 (no floor) and MAX to 0,
                // which the trail reads as "no ceiling" - so leaving them unset keeps the
                // old unfiltered behaviour exactly.
                _realCpu.ReadTrailMinVirtual = ParseHexEnv("ND500_READTRAIL_MIN", 0u);
                _realCpu.ReadTrailMaxVirtual = ParseHexEnv("ND500_READTRAIL_MAX", 0u);
                if (_realCpu.ReadTrailMinVirtual != 0 || _realCpu.ReadTrailMaxVirtual != 0)
                    TestContext.Out.WriteLine(
                        $"[setup] data trail WINDOW 0x{_realCpu.ReadTrailMinVirtual:X8}..0x{_realCpu.ReadTrailMaxVirtual:X8}");
                // Record every access to the swapper's own DSEG cell. The failing
                // read at 0x08008781 loads it into R and finds ZERO; the disk image
                // has it zero BY DESIGN, so the swapper is meant to fill it during
                // its own init. Recording says whether that write is attempted.
                // ND500_WATCH_RECORD=<hex VA> retargets it without a rebuild - the hunt
                // walks BACKWARDS from the failing read to whoever should have supplied
                // the value, and each step needs a different address.
                //   0x0802620C - the DSEG cell the failing read loads into R
                //   0x08024374 - b.24 of frame 0x08024360, the value that cell is
                //                COPIED FROM by the store at 0x08008713 (measured zero)
                string watchText = Environment.GetEnvironmentVariable("ND500_WATCH_RECORD");
                uint watchAddr = 0x0802620C;
                if (!string.IsNullOrEmpty(watchText))
                {
                    string hex = watchText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        ? watchText.Substring(2)
                        : watchText;
                    if (uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint parsed))
                    {
                        watchAddr = parsed;
                    }
                }
                _realCpu.WatchRecordAddress = watchAddr;
                TestContext.Out.WriteLine($"[setup] recording watch on VA=0x{watchAddr:X8}");
                TestContext.Out.WriteLine(
                    "[setup] REAL-CPU lane: functional CpuND500 + Nd500CpuProcessBridge; "
                    + "emulated SINTRAN MON layer is DISABLED, MON calls go to the ND-100");
            }
            else if (Environment.GetEnvironmentVariable("ND500UC_BOOT_SERVICER") == "1")
            {
                _adapter = null!;
            }
            else
            {
                ControlStore bootCs = new ControlStore();
                bootCs.LoadImage(TestDataFiles.Require("Nd500Microcode", "CONT-STORE-10611.DATA"));
                _adapter = _nd500if.AttachMicrowordCpu(new CpuND500UC(bootCs));
            }

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            byte[] data = IsProgramTest ? ReadProgramDisk() : File.ReadAllBytes(_imagePath);
            bool mounted = _machine.AttachDeviceFile("BD0", _imagePath, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount BIGDISK0-L on bd0: {_machine.LastAttachError}");
            TestContext.Out.WriteLine($"[setup] mounted pack: {_imagePath}");

            // OPTIONAL SECOND VOLUME on the floppy drive. Some ND-500 products are not
            // shipped as a self-contained .DOM: LED and the LINKAGE-LOADER ship as
            // :LINK/:PSEG/:DSEG triples registered in a DESCRIPTION FILE, and that registry
            // stores an ABSOLUTE reference back to the distribution volume - MEASURED:
            //     place-domain LED-B03
            //     ERROR IN PLACE SEGMENT.  SEGMENT NAME:
            //     (211160B03-XX-01D:FLOPPY-USER)LED-B03PSEG
            //     DIRECTORY NOT ENTERED
            // Copying the segments to the pack does NOT satisfy that - the name resolves to a
            // volume and a user, not to a file. Mounting the original distribution image makes
            // the reference resolve as written, which is what a real site did before running
            // the installer. FD0 -> the floppy controller (ND100Machine.ResolveDeviceTypeCode).
            string floppyPath = Environment.GetEnvironmentVariable("ND500_FLOPPY");
            if (!string.IsNullOrWhiteSpace(floppyPath) && File.Exists(floppyPath))
            {
                byte[] fdData = File.ReadAllBytes(floppyPath);
                bool fdMounted = _machine.AttachDeviceFile("FD0", floppyPath, fdData, loadBootStrap: false);
                TestContext.Out.WriteLine(fdMounted
                    ? $"[setup] mounted floppy FD0: {floppyPath}"
                    : $"[setup] FLOPPY MOUNT FAILED: {_machine.LastAttachError}");
            }
            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");

            // App-like timing (the functional harness's Bug-B resolution):
            // wall-clock RTC + a large, sleep-free pump. The Test-mode
            // deterministic RTC makes SINTRAN's CS-load verify blow its
            // RTC-tick budget; the app's timing completes it.
            _stage = "start of SINTRAN";
            _stageMicrowords = 0;
            _nd500Clock.Reset();
            _stageClock.Restart();
            _batchCycles = 2_000_000;
            var devs = _machine.systemBus?.GetIODevices16();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                    if (devs[i] is NDBusRTC rtc)
                    {
                        rtc.WallClockPacing = true;
                        // Wall-clock pacing keeps SINTRAN's CS-load verify honest, but it
                        // also makes the ND-500 engine, which runs
                        // on the ND-100 thread, leak its host time into the RTC and burn
                        // SINTRAN's ND-500 timeout (LINKER-B01 / CAT-CAT5, 2026-09-06). Freeze
                        // the host clock around that run - the ND-500 is concurrent on real HW.
                        if (_nd500if != null)
                        {
                            _nd500if.PauseHostClock = () =>
                            {
                                rtc.PauseWallClock();
                                if (!_messageRuns)
                                {
                                    NoteMessage(false);
                                    _messageRuns = true;
                                }

                                _nd500Clock.Start();
                            };
                            _nd500if.ResumeHostClock = () =>
                            {
                                _nd500Clock.Stop();
                                _lastNd500Work = _stageClock.Elapsed;
                                if (!_adapter.Running)
                                {
                                    NoteMessage(true);
                                    _messageRuns = false;
                                }

                                rtc.ResumeWallClock();
                            };
                        }
                    }
            }
        }

        // The time of each stage: a stage begins with a command that is typed and ends with the next one. _nd500Clock runs only while the card
        // runs the microcode CPU, so the rest is the ND-100, the discs and the waiting of the test.
        private readonly System.Diagnostics.Stopwatch _stageClock = new System.Diagnostics.Stopwatch();
        private readonly System.Diagnostics.Stopwatch _nd500Clock = new System.Diagnostics.Stopwatch();
        private string _stage = "start of SINTRAN";
        private long _stageMicrowords;
        private TimeSpan _lastNd500Work;    // in the time of the stage: when the card last ran the CPU

        /// <summary>
        /// Prints a message to the ND-500: one that ends a pause of more than half a second, and with ND500UC_MESSAGES=1 every message.
        /// </summary>
        /// <param name="after">
        /// True when the CPU has run, false before it does.
        /// </param>
        private void NoteMessage(bool after)
        {
            double idle = (_stageClock.Elapsed - _lastNd500Work).TotalSeconds;
            if (!_everyMessage && (after || idle <= 0.5))
            {
                return;
            }

            // While the control store is loaded the card gets this signal for every word, and the CPU does not run.
            if (_nd500if.MicrowordClockStopped || _nd500if.MicrowordMar == 0)
            {
                return;
            }

            uint message = (_nd500if.MicrowordMar & 0xFFFFFF) << 1;
            message = message >= _nd500if.SharedMemoryStart ? message - _nd500if.SharedMemoryStart : message;
            // The words of a message: 2 state, 4 process, 6 function, 11B stop reason, 13B monitor call.
            string words = "";
            ReadOnlySpan<byte> places = [2, 4, 6, 9, 11];
            for (int i = 0; i < places.Length; i++)
            {
                words += " " + Convert.ToString(_nd500if.ReadSharedMemoryWord(message + (uint)places[i] * 2), 8) + "B";
            }

            if (after)
            {
                words += $", {_adapter.Cpu.TickCount - _messageMicrowords} microwords, back in idle: {_adapter.LastRunReachedIdle}";
            }

            _messageMicrowords = _adapter.Cpu.TickCount;
            TestContext.Out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[time]   at {_stageClock.Elapsed.TotalSeconds:F2} s {(after ? "done  " : $"idle {idle:F1} s")} message {message:X6} state, process, function, stop reason, call:{words}"));
        }

        private long _messageMicrowords;
        private bool _messageRuns;          // the card gives the CPU its time in many short parts
        private readonly bool _everyMessage = Environment.GetEnvironmentVariable("ND500UC_MESSAGES") == "1";

        /// <summary>
        /// Prints the time of the stage that ends here, and begins the next one.
        /// </summary>
        /// <param name="next">
        /// The name of the next stage, or null at the end of the test.
        /// </param>
        private void NextStage(string? next)
        {
            long microwords = _adapter?.Cpu?.TickCount ?? 0;
            // A start of the microcode sets the counter to 0.
            long done = microwords >= _stageMicrowords ? microwords - _stageMicrowords : microwords;
            TestContext.Out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[time] {_stageClock.Elapsed.TotalSeconds,7:F1} s, of it ND-500 {_nd500Clock.Elapsed.TotalSeconds,6:F2} s, {done,10} microwords: {_stage}"));
            _stageMicrowords = microwords;
            _stage = next ?? "";
            _nd500Clock.Reset();
            _lastNd500Work = TimeSpan.Zero;
            _stageClock.Restart();
        }

        [TearDown]
        public void TearDown()
        {
            NextStage(null);

            // CLOSE ANY OPEN LOAD LOG FIRST, BEFORE THE MACHINE GOES.
            //
            // StartLoadLog/StopLoadLog are paired inside the test BODY, so a test that throws
            // between them - which is the normal outcome while something is broken - leaves the
            // writer open on a file the NEXT test wants. It then dies on a file lock, which
            // looks like a fresh defect and is just the previous failure still holding a handle.
            // Reported from the neighbouring octobus harness 2026-08-27, where it cost a run
            // after an unrelated TearDown fix; the same shape is latent here.
            try { _adapter?.Cpu?.StopLoadLog(); }
            catch (Exception ex) { TestContext.Out.WriteLine($"TearDown StopLoadLog threw: {ex.Message}"); }

            if (_machine != null)
            {
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
                try { _machine.StopCpu("test teardown"); }
                catch (Exception ex) { TestContext.Out.WriteLine($"TearDown StopCpu threw: {ex.Message}"); }
            }
            _machine = null!;
            _nd500if = null!;
            _adapter = null!;

            // NULL THE REAL-CPU HANDLES TOO. Setup currently re-attaches unconditionally, so
            // leaving these set is harmless TODAY - but it is one guard away from silent
            // nonsense, and that exact failure has already happened next door.
            //
            // MEASURED on the octobus harness, 2026-08-27 (reported by that session): its
            // TearDown nulled the machine but not the CPU, and its attach guarded on the CPU
            // being null. So only the FIRST test in a batch attached a real CPU; every later
            // one ran with nothing behind the interface card and the console printed
            // "ND-500(0) error: The Swapper stopped" - genuine SINTRAN output, entirely
            // convincing, and measuring nothing. Five results were lost before the tell was
            // spotted: they had all halted at the identical PC, while the same test passed
            // when run alone.
            //
            // Clearing them here means a future guard cannot resurrect that bug.
            _bridge = null!;
            _realCpu = null!;

            _pumpedOnce = false;
            lock (_consoleLock) _console.Clear();
        }

        // ── console plumbing (identical shape to the functional harness) ──

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock) _console.Append(c);
        }

        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;
            _machine.Run(pc, _batchCycles);

            // SAMPLE HERE, NOT IN A WAIT LOOP. First attempt put this in RunFor() and got
            // total=1 sample for a 300-second run, because the run phase does not wait in
            // RunFor at all - the instrument was never on the lane it was built for.
            // Pump() is the single choke point EVERY wait helper calls, so sampling here
            // cannot miss the phase regardless of which loop is spinning.
            SamplePc();
        }

        private bool RunUntil(string marker, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                if (ConsoleText().Contains(marker)) return true;
                Thread.Yield();
            }
            return false;
        }

        private int RunUntilAny(int fromOffset, int timeoutMs, params string[] markers)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i])) return i;
                }
                Thread.Yield();
            }
            return -1;
        }

        /// <summary>
        /// Issue an ND-500 monitor command that puts up ONE sub-prompt, answer it, and
        /// dump the whole exchange. Measured 2026-08-21: `list-active-segments` asks
        /// "Process number:" and a bare CR closes it without printing anything, so the
        /// answer has to be typed once the prompt is on screen.
        /// </summary>
        private void SegmentProbe(string command, string answer)
        {
            int at = ConsoleLength();
            Type(command);
            // Wait for either the sub-prompt or the plain prompt coming back.
            int which = RunUntilAny(at, 60_000, "number", "N500:");
            if (which == 0)
            {
                Type(answer);
                RunUntilAny(at, 60_000, "N500:");
            }
            TestContext.Out.WriteLine($"----- {command} {answer} console -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(at, ConsoleText().Length)));
        }

        // ---------------- PC SAMPLER: names a spin site ----------------------------
        // WHY THIS EXISTS. A run that burns CPU while making NO monitor calls is spinning,
        // and nothing in the monitor-call log can say where: the log only has entries for
        // calls that happened, and a spin is defined by the absence of them. The only thing
        // that NAMES the site is the program counter. Counting where P sits during the pump
        // loop turns "AUTOMAKE hangs" into "AUTOMAKE hangs at 0xNNNNNNNN".
        //
        // HONEST LIMITS - read before quoting a result from this:
        //  - It is a SAMPLER, not a trace. It sees P only at pump boundaries, so a site the
        //    pump never lands on is invisible. A flat histogram is absence of evidence, NOT
        //    evidence the machine is healthy.
        //  - P is shared: when the swapper (process 0) runs, these samples are the SWAPPER's
        //    PC, not the user program's. A hot address must be attributed to a process before
        //    it means anything - see the engine-local-state-dies-at-a-context-switch note.
        //  - Fixed slot count: once full, new addresses are DROPPED and counted, so a
        //    "dropped" figure above zero means the histogram is partial and the top entry is
        //    not guaranteed to be the true top.
        private const int PcSampleSlots = 256;
        private readonly uint[] _pcSampleAddr = new uint[PcSampleSlots];
        private readonly int[] _pcSampleHits = new int[PcSampleSlots];
        private int _pcSampleUsed;
        private long _pcSampleTotal;
        private long _pcSampleDropped;
        private long _pcSampleWait;       // samples taken while the CPU was WAIT-parked
        private long _pcSampleRunning;    // samples taken while it was NOT parked

        /// <summary>Record one observation of the real CPU's P. Cheap enough for the pump loop.</summary>
        private void SamplePc()
        {
            if (_realCpu == null) return;
            uint p = _realCpu.regs.P;
            _pcSampleTotal++;
            // ALSO TALLY stopMode. A PC that never moves has TWO readings that look identical
            // from P alone: the CPU is PARKED (WAIT) and nobody restarted it, or it is RUNNING
            // and failing to advance. Those need opposite fixes - one is a missing wake-up in
            // the message layer, the other is an instruction that never retires. stopMode is
            // the discriminator, and it costs one field read.
            if ((_realCpu.StopMode & RetroCore.CPU.Base.StopMode.WAIT) != 0)
                _pcSampleWait++;
            else
                _pcSampleRunning++;
            for (int i = 0; i < _pcSampleUsed; i++)
            {
                if (_pcSampleAddr[i] == p) { _pcSampleHits[i]++; return; }
            }
            if (_pcSampleUsed < PcSampleSlots)
            {
                _pcSampleAddr[_pcSampleUsed] = p;
                _pcSampleHits[_pcSampleUsed] = 1;
                _pcSampleUsed++;
                return;
            }
            _pcSampleDropped++;   // histogram is now partial - reported, never hidden
        }

        /// <summary>Top sampled PCs, hottest first. Manual selection - no LINQ in this repo.</summary>
        private string PcSampleReport(int top)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("PC-SAMPLES total=").Append(_pcSampleTotal)
              .Append(" distinct=").Append(_pcSampleUsed)
              .Append(" dropped=").Append(_pcSampleDropped)
              .Append(" WAIT-parked=").Append(_pcSampleWait)
              .Append(" running=").Append(_pcSampleRunning);
            if (_pcSampleTotal == 0) { sb.Append(" (no samples - the pump never ran)"); return sb.ToString(); }
            // copy so the report does not disturb the live counters
            uint[] addr = new uint[_pcSampleUsed];
            int[] hits = new int[_pcSampleUsed];
            for (int i = 0; i < _pcSampleUsed; i++) { addr[i] = _pcSampleAddr[i]; hits[i] = _pcSampleHits[i]; }
            int n = top < _pcSampleUsed ? top : _pcSampleUsed;
            for (int k = 0; k < n; k++)
            {
                int best = k;
                for (int i = k + 1; i < _pcSampleUsed; i++) if (hits[i] > hits[best]) best = i;
                int th = hits[k]; hits[k] = hits[best]; hits[best] = th;
                uint ta = addr[k]; addr[k] = addr[best]; addr[best] = ta;
                double pct = 100.0 * hits[k] / _pcSampleTotal;
                sb.Append(Environment.NewLine).Append("    P=0x").Append(addr[k].ToString("X8"))
                  .Append("  hits=").Append(hits[k]).Append("  (").Append(pct.ToString("F1")).Append("%)");
            }
            return sb.ToString();
        }

        /// <summary>
        /// LIST-FILES asks "OUTPUT FILE:". An empty answer is the terminal.
        /// </summary>
        /// <param name="from">
        /// The place in the console text where the command was typed.
        /// </param>
        private void AnswerOutputFile(int from)
        {
            if (RunUntilAny(from, 60_000, "OUTPUT FILE:", "@") == 0)
            {
                int at = ConsoleLength();
                Type("");
                RunUntilAny(at, 60_000, "@");
            }
        }

        private void RunFor(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Pump();
                Thread.Yield();
            }
        }

        private void Type(string text, bool enter = true)
        {
            if (text.Length > 0)
            {
                NextStage(text);
            }

            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter) _machine.SerialDataOutput('\r');
        }

        private int TypeThenExpect(string text, int timeoutMs, params string[] markers)
        {
            int at = ConsoleLength();
            Type(text);
            return RunUntilAny(at, timeoutMs, markers);
        }

        /// <summary>Assert with the FULL console transcript attached on failure, so a
        /// failed boot step is never a blind timeout (the L2-100 image taught this:
        /// a five-minute silent fail with no transcript is useless evidence).</summary>
        private void StepAssert(bool ok, string what)
        {
            if (!ok)
            {
                DumpConsole($"FAILED at: {what}");
                DumpEngineState($"FAILED at: {what}");
            }
            Assert.That(ok, Is.True, what);
        }

        /// <summary>Boot to RUNNING, log in as SYSTEM (empty password), SET-AVAILABLE.</summary>
        private void BootAndLogin()
        {
            StepAssert(RunUntil("SINTRAN III RUNNING", 300_000), "boot reached 'SINTRAN III RUNNING'");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            StepAssert(RunUntilAny(ConsoleLength(), 30_000, "ENTER") >= 0, "login prompt after ESC");
            StepAssert(TypeThenExpect("system", 30_000, "PASSWORD") >= 0, "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            StepAssert(RunUntilAny(atPw, 30_000, "@") >= 0, "empty pw -> @");
            // SET-AVAILABLE before @nd-500, exactly as the functional D4
            // harness does on this image (Ronny 2026-07-31). Note for the
            // record: '"ND-500" NO SUCH FILE NAME' after @nd-500 appears both
            // with and without this step when the ND-500 side answers nothing
            // (measured, three runs) - the step alone does not make the
            // machine available; an answering ND-500 does.
            int atAvail = ConsoleLength();
            Type("set-avail");
            StepAssert(RunUntilAny(atAvail, 60_000, "@") >= 0, "set-avail -> @");

            // TERMINAL TYPE, AT THE SINTRAN LEVEL, BEFORE THE ND-500 MONITOR IS ENTERED.
            //
            // WHY IT HAS TO BE HERE. LED asks SINTRAN for the terminal type with MON 16B
            // MGTTY. Answering LED's OWN "Terminal type" prompt does not work - that prompt
            // is the FALLBACK it reaches after MGTTY told it nothing, and by then it is too
            // late. So the type has to be set on the SINTRAN side first, which means before
            // @ND-500, because inside the monitor there is no SINTRAN command line any more.
            // (Ronny, repeatedly since 2026-08-23; independently measured on the octobus lane.)
            //
            // MEASURED CONFIRMATION 2026-08-27: running LED-FORTRAN-A01 on this lane WITHOUT
            // this step printed the whole terminal-type table and stopped at "Terminal type ".
            // That is the program itself saying the step is missing.
            //
            // 93 = Tandberg TDV 2200/9S ND-NOTIS, 6 = VT100. Left UNSET by default so every
            // existing gate behaves exactly as before; set ND500_TERMINAL_TYPE to switch it on.
            //
            // NO SPACE AFTER THE COMMAND NAME, and both parameters supplied. SET-TERMINAL-TYPE
            // PROMPTS, and a prompting command with a missing parameter eats the NEXT line we
            // send - which is how three earlier LED runs were lost. "SET-T-T,,93" gives
            // parameter 1 (terminal number) blank, meaning "mine", and parameter 2 = the type.
            // The comma straight after the name keeps the two aligned; a space would already
            // separate name from parameter 1 and shift everything one slot right, exactly as
            // measured on ENTER-DIRECTORY above.
            // CREATE A WORK FILE, AT THE SINTRAN LEVEL, BEFORE THE MONITOR IS ENTERED.
            //
            // A domain whose data segment carries the loader's "F" attribute expects the
            // operator to have a file ready for it (see the ND500_OPEN_FILE block further
            // down). That file has to exist first, and it has to be the right SHAPE:
            // @CREATE-FILE with a page count GREATER THAN ZERO creates a CONTIGUOUS file,
            // while zero pages creates an empty one that only becomes indexed on first write.
            // Contiguous is what mapping a file as a segment needs.
            //
            // Measured 2026-08-27: connecting (SCRATCH)SCRATCH02 instead answered NO SUCH FILE
            // NAME - the pack's scratch files are all zero-page anyway, on every pack checked,
            // so they are not a substitute for creating one.
            //
            // Both parameters on the line: CREATE-FILE prompts for what it is not given, and a
            // prompting command eats the NEXT line we send.
            string createFileSpec = Environment.GetEnvironmentVariable("ND500_CREATE_FILE");
            if (!string.IsNullOrWhiteSpace(createFileSpec))
            {
                int atCreate = ConsoleLength();
                Type("CREATE-FILE " + createFileSpec);
                StepAssert(RunUntilAny(atCreate, 60_000, "@") >= 0,
                    "CREATE-FILE " + createFileSpec + " -> @ (a hang means it is still prompting)");
                TestContext.Out.WriteLine("[gate5R] CREATE-FILE " + createFileSpec + " ->");
                TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atCreate, ConsoleText().Length)));
            }

            string terminalType = Environment.GetEnvironmentVariable("ND500_TERMINAL_TYPE");
            if (!string.IsNullOrWhiteSpace(terminalType))
            {
                int atType = ConsoleLength();
                Type("SET-T-T,," + terminalType);
                StepAssert(RunUntilAny(atType, 60_000, "@") >= 0,
                    "SET-T-T,," + terminalType + " -> @ (a hang here means the command is still "
                    + "prompting, i.e. it wants a parameter we did not give)");
                TestContext.Out.WriteLine("[gate5R] terminal type set to " + terminalType
                    + " BEFORE the ND-500 monitor");
            }
        }

        /// <summary>Enter the ND-500 monitor (this is where SINTRAN meets the 5CLOST
        /// gate and auto-loads the control store into the 5015/engine).</summary>
        private void EnterMonitor()
        {
            StepAssert(TypeThenExpect("nd-500", 240_000, "N500:") >= 0,
                "@nd-500 -> N500: (includes the auto CS load on first contact)");
        }

        /// <summary>
        /// Append one gate line to a plain file as well as to <c>TestContext.Out</c>.
        ///
        /// WHY A FILE. The gate lines are the measurements a run exists to produce, and until now
        /// the ONLY way to see them was `dotnet test -v:n` or a detailed console logger - which
        /// marshals every byte of this harness's very large output back through the vstest IPC.
        /// Measured 2026-08-26 on three runs of gate 5R, same binaries, same filter:
        ///     -v:n                        -> test host process crashed, no output at all
        ///     default verbosity           -> PASSED in 2m51s, but the gate lines are discarded
        ///     console;verbosity=detailed  -> test host process crashed again
        /// So the only run that completed was the one that threw the answer away, and the two that
        /// would have shown it died carrying it. That is not a flaky test - it is an instrument
        /// that cannot be read without breaking it.
        ///
        /// A file sidesteps the whole problem: it is written as the run goes, it survives a host
        /// crash, and it needs no verbosity at all. Override the location with ND500UC_GATEFILE.
        /// </summary>
        private static void GateLine(string line)
        {
            TestContext.Out.WriteLine(line);
            try
            {
                string path = Environment.GetEnvironmentVariable("ND500UC_GATEFILE");
                if (string.IsNullOrWhiteSpace(path))
                {
                    // PER-TEST FILE, not one fixed name. With a single shared path every run
                    // appends into the same file and two runs interleave silently - and reading
                    // a gate line from the WRONG run is indistinguishable from reading it from
                    // this one. Naming it after the test keeps runs apart; ND500UC_GATEFILE
                    // still overrides when you want them together on purpose.
                    string testName = TestContext.CurrentContext?.Test?.Name ?? "unknown";
                    for (int i = 0; i < testName.Length; i++)
                        if (!char.IsLetterOrDigit(testName[i]) && testName[i] != '-')
                            testName = testName.Replace(testName[i], '-');
                    path = Path.Combine(Path.GetTempPath(), "nd500uc-gates-" + testName + ".log");
                }
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception ex)
            {
                // A diagnostic must never fail the run it is diagnosing.
                TestContext.Out.WriteLine($"[gate file] could not write: {ex.Message}");
            }
        }

        /// <summary>
        /// Dump the emulated console, to TestContext.Out in full and to the gate file as a bounded
        /// tail.
        ///
        /// WHY THE GATE FILE TOO. The end-of-run gate block already writes a console tail, but it
        /// only runs if the test REACHES it - and a run that dies during boot or setup never does.
        /// Measured 2026-08-26: adding a floppy mount made gate 5R fail at 5m28s with NO gate file
        /// at all, so the one run whose console would have explained the new failure was the one
        /// run that could not report it. DumpConsole is called on the failure path
        /// (`DumpConsole($"FAILED at: {what}")`) as well as at the end, so routing it here means a
        /// failure anywhere leaves its console behind.
        ///
        /// This is the third time in one session that an instrument has been unreadable exactly
        /// when it mattered: the gate lines needed a verbosity that killed the host, the
        /// shadow-fallback counter had no denominator, and now the console tail sat behind the
        /// failure it was meant to describe. The pattern is always "the observation point is past
        /// the thing being observed" - move the observation point, do not retry harder.
        /// </summary>
        private void DumpConsole(string tag)
        {
            TestContext.Out.WriteLine($"----- captured console ({tag}) -----");
            string text = ConsoleText() ?? string.Empty;
            TestContext.Out.WriteLine(text);

            const int TailChars = 1500;
            string tail = text.Length > TailChars ? text.Substring(text.Length - TailChars) : text;
            GateLine($"----- console ({tag}), last {TailChars} chars -----");
            GateLine(tail.Replace("\r", ""));
        }

        private void DumpEngineState(string label)
        {
            if (_adapter == null)
            {
                TestContext.Out.WriteLine($"[{label}] (servicer mode - no engine attached) " +
                    $"3022.STATUS=0x{(ushort)_nd500if.Read(2):X4}");
                return;
            }
            var cpu = _adapter.Cpu;
            // THE SWAPPER'S OWN CONTEXT BLOCK, on the lane that WORKS (2026-08-24).
            //
            // The macro lane starts the swapper from block 0x25100 with P=4 and dies, because the
            // swapper's capability table gives segment 0 a ZERO program capability - so a fetch at
            // P=4 has no capability at all. The microword lane runs the same swapper successfully,
            // so its block 0x25100 must hold something else. Which value is the whole question,
            // and dumping it here - right after START-SWAPPER - answers it without a 35 MB
            // microword log, whose window opened too late to contain the swapper's own 3WREG.
            //
            // Blocks are (X5CPU+1)*400B from the register-block base that SINTRAN patches into
            // control-store cell 007773B, so 0x25100 is process 0 = the swapper.
            var ctxSb = new System.Text.StringBuilder();
            for (uint o = 0; o < 16; o += 4)
            {
                ctxSb.Append(cpu.Memory.Read(0x00025100u + o, 4).ToString("X8"));
                ctxSb.Append(' ');
            }
            TestContext.Out.WriteLine($"[{label}] ctx block @0x00025100 P/L/B/R = {ctxSb}");
            TestContext.Out.WriteLine(
                $"[{label}] Mpc={Convert.ToString(cpu.State.Mpc, 8)}B idle={_adapter.EngineIdle} " +
                $"ticks={cpu.TickCount} P=0x{cpu.Regs.P:X8} S2=0x{cpu.Regs.S2:X} " +
                $"lastRunReachedIdle={_adapter.LastRunReachedIdle} " +
                $"3022.STATUS=0x{(ushort)_nd500if.Read(2):X4} " +
                $"5015 loads={_nd500if.ControlII.ControlStoreLoadCount} maxWA=0x{_nd500if.ControlII.ControlStoreMaxLoadedWa:X4}");
            // The macro opcode the engine last decoded, and the map row it got.
            // On an ILLEGAL INSTRUCTION CODE stop this names the hole directly
            // instead of leaving it to be inferred from a file offset. The
            // opcode bytes came from memory the ND-100 delivered by 14B RESIWR,
            // so reading them back is not the engine corroborating itself.
            int lastOpcode = cpu.Prefetch.Opcode;
            var lastRow = DispatchMap500.Lookup(lastOpcode);
            TestContext.Out.WriteLine(
                $"[{label}] last decoded opcode = {Convert.ToString(lastOpcode, 8)}B (0x{lastOpcode:X}) " +
                $"-> map entry {Convert.ToString(lastRow.Entry, 8)}B grade={lastRow.Grade} " +
                $"(illegal entry = {Convert.ToString(DispatchMap500.IllegalEntry, 8)}B)");
            // THE MACRO TRAIL - the last decoded instruction addresses. An
            // illegal-instruction stop on a byte that is plainly DATA means an
            // earlier branch went wrong, and only the trail can tell that apart
            // from a genuine unmapped opcode. Printed as PSEG offsets too
            // (P - 0x08000000), which is what the file dumps are indexed by.
            // The MICROWORD path, for stops the MM fault trail cannot see - a
            // trap the microcode raises itself (illegal instruction code, ILLEGAL
            // OPERAND SPECIFIER, ...) leaves no memory fault behind, so the only
            // record of how the machine got there is the words it executed.
            TestContext.Out.WriteLine($"[{label}] CS/P path (last 160): {cpu.CsPTail(160)}");

            // FULL P, not the 24-bit offset (2026-09-02): the linkage loader's
            // trail ended in small offsets 0xB2/0xCA/0xD1/0x72 that read as PSEG
            // offsets and were segment-31 MON trampoline entries - the segment
            // byte was the information. With the OPCODE per entry the trail
            // reads as a program and the MON numbers read off the trampoline
            // address (Ronny: "extend with more logging").
            uint[] trail = cpu.Prefetch.MacroTrail(out uint[] trailB, out ushort[] trailOp, out uint[] trailR, out uint[] trailW1);
            var tb = new StringBuilder($"[{label}] macro trail (oldest first, P:opcode/B/R/W1"
                + (cpu.Prefetch.MacroTrailFreezeAt != 0xFFFFFFFF ? $", frozen at 0x{cpu.Prefetch.MacroTrailFreezeAt:X8}" : "")
                + "): ");
            for (int i = 0; i < trail.Length; i++)
            {
                tb.Append(trail[i].ToString("X8")).Append(':').Append(trailOp[i].ToString("X"))
                  .Append('/').Append(trailB[i].ToString("X8"))
                  .Append('/').Append(trailR[i].ToString("X8"))
                  .Append('/').Append(trailW1[i].ToString("X8")).Append(' ');
            }
            TestContext.Out.WriteLine(tb.ToString());
        }

        // ═══════════════════════════════════════════════════════════════════
        // GATE 1: SINTRAN's own control-store load reaches the engine.
        // ═══════════════════════════════════════════════════════════════════
        [Test]
        public void Gate1_SintranLoadsControlStore_EngineParksInIdle()
        {
            BootAndLogin();

            EnterMonitor();
            DumpEngineState("after @nd-500");

            // MEASURED on the July pack (2026-08-18): monitor ENTRY only stops
            // the micro clock (STATUS 0x0200 = MPSTO, the load PREPARATION);
            // the CS download itself runs on the first ND-500 operation - the
            // FullFlow captures show `status` printing "> Loading Control
            // Store". So drive one command before judging the gate.
            int atStatus = ConsoleLength();
            Type("status");
            int statusDone = RunUntilAny(atStatus, 240_000, "N500:");
            DumpEngineState("after status");

            // MAPPING EVIDENCE: dump what the 5015 part store actually received
            // for words 0-2 next to the engine's synced words and the FILE's
            // known PACKED18 word 0 (0000 0000 0000 000C 7000 9000 0000 0198
            // 2973, CS8..CS0) - the permutation SINTRAN's loader really uses
            // can be read straight off this.
            for (int w = 0; w < 3; w++)
            {
                var sb = new StringBuilder($"[gate1] 5015 word {w} parts 0..8: ");
                for (int p = 0; p < ND500ControlII.CS_PARTS_PER_WORD; p++)
                    sb.Append($"{_nd500if.ControlII.ReadControlStorePart(w, p):X4} ");
                TestContext.Out.WriteLine(sb.ToString());
                TestContext.Out.WriteLine(
                    $"[gate1] engine word {w}: Hi={_adapter.Cpu.Cs.Hi[w]:X16} Mid={_adapter.Cpu.Cs.Mid[w]:X16} Arg={_adapter.Cpu.Cs.Arg[w]:X4}");
            }
            // Also sample a few HIGH WAs so the address scheme shows itself.
            foreach (int w in new[] { 0x1FFF, 0x2000, 0x38E3 })
            {
                var sb = new StringBuilder($"[gate1] 5015 word 0x{w:X4} parts 0..8: ");
                for (int p = 0; p < ND500ControlII.CS_PARTS_PER_WORD; p++)
                    sb.Append($"{_nd500if.ControlII.ReadControlStorePart(w, p):X4} ");
                TestContext.Out.WriteLine(sb.ToString());
            }

            DumpConsole("gate1");
            StepAssert(statusDone >= 0, "status returned to N500: (CS load + swapper load inside)");

            // The engine must have serviced SINTRAN's first-contact traffic
            // (the version probe at minimum) and be parked back in IDLE.
            Assert.That(_adapter.ControlStoreLoaded, Is.True, "engine control store present");
            Assert.That(_adapter.EngineIdle, Is.True, "engine must park in the IDLE loop (011014-011021B)");
            Assert.That(_adapter.Cpu.TickCount, Is.GreaterThan(100),
                "the engine must have executed real activates for SINTRAN (more than the init path)");

            // Did SINTRAN push its own (SYSTEM)CONTROL-STORE:DATA through the
            // 5015? Measured, not assumed: a version match may legally skip it.
            long loads = _nd500if.ControlII.ControlStoreLoadCount;
            TestContext.Out.WriteLine(
                $"[gate1] 5015 CS LOAD strobes = {loads}, maxWA = 0x{_nd500if.ControlII.ControlStoreMaxLoadedWa:X4}; " +
                $"engine CS word0 CS0 (version) = {Convert.ToString(_adapter.Cpu.Cs.Arg[0], 8)}B " +
                $"(CONT-STORE-10611 = 24563B)");
            if (loads == 0)
            {
                TestContext.Out.WriteLine(
                    "[gate1] SINTRAN did NOT reload the control store - it accepted the engine's " +
                    "MICFU-1 version answer (the real microcode's own reply). The 5015->engine sync " +
                    "seam is exercised by the RETG5 path only when a load happens.");
            }

            // GOLD: diff the SINTRAN-loaded store against our reference image.
            // Expect near-identity if the pack carries the same 10611 revision;
            // the doc'd post-load patched words (ND-60.136.04A) may differ.
            ControlStore reference = new ControlStore();
            reference.LoadImage(TestDataFiles.Require("Nd500Microcode", "CONT-STORE-10611.DATA"));
            int diffs = 0;
            var cs = _adapter.Cpu.Cs;
            for (int w = 0; w < ControlStore.WordCount; w++)
            {
                if (cs.Hi[w] != reference.Hi[w] || cs.Mid[w] != reference.Mid[w] || cs.Arg[w] != reference.Arg[w])
                {
                    diffs++;
                    if (diffs <= 16)
                        TestContext.Out.WriteLine(
                            $"[gate1] CS diff @{Convert.ToString(w, 8)}B: loaded {cs.Hi[w]:X16}/{cs.Mid[w]:X16}/{cs.Arg[w]:X4} " +
                            $"vs file {reference.Hi[w]:X16}/{reference.Mid[w]:X16}/{reference.Arg[w]:X4}");
                }
            }
            TestContext.Out.WriteLine($"[gate1] loaded-vs-CONT-STORE-10611 diff words = {diffs} / {ControlStore.WordCount}");
        }

        // ═══════════════════════════════════════════════════════════════════
        // Mailbox conversation capture: decode the adapter's TAG-OUT strobe
        // trace into per-activate message records - the REAL SINTRAN protocol.
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>Decode + print the strobe trace as activate-by-activate mailbox
        /// traffic. Each ResetActivate starts a record; DMA reads/writes are printed
        /// with their word offset from the first header read after it.
        /// BULK DMA IS COLLAPSED: a 14B RESIWR chunk moves a whole ND-500 page four
        /// bytes at a time, so a full swapper delivery is tens of thousands of DMA
        /// strobes. Runs of accesses outside the 0-63 header window are printed as one
        /// summary line - the header words are the protocol, the bulk is payload.</summary>
        private void DumpMailboxConversation(List<Nd3022TraceEntry> t, string label)
        {
            TestContext.Out.WriteLine($"----- mailbox conversation ({label}); {t.Count} strobes -----");
            uint msgBase = 0;
            int line = 0;
            int bulkRun = 0;              // consecutive out-of-header DMA accesses not yet reported
            uint bulkFirst = 0, bulkLast = 0;
            for (int i = 0; i < t.Count && line < 4000; i++)
            {
                var e = t[i];
                // Flush a pending bulk run whenever a non-bulk strobe arrives.
                bool isBulk = (e.Op == Nd3022Op.DmaRead || e.Op == Nd3022Op.DmaWrite)
                              && msgBase != 0 && (e.Address - msgBase) >= 64;
                if (!isBulk && bulkRun > 0)
                {
                    TestContext.Out.WriteLine(
                        $"    .... {bulkRun} bulk DMA words 0x{bulkFirst:X6}..0x{bulkLast:X6}");
                    line++;
                    bulkRun = 0;
                }
                if (isBulk)
                {
                    if (bulkRun == 0) bulkFirst = e.Address;
                    bulkLast = e.Address;
                    bulkRun++;
                    continue;
                }
                switch (e.Op)
                {
                    case Nd3022Op.ResetActivate:
                        TestContext.Out.WriteLine("  ── ACTIVATE (TAG 5 reset-activate) ──");
                        msgBase = 0;
                        line++;
                        break;
                    case Nd3022Op.DmaRead:
                    case Nd3022Op.DmaWrite:
                    {
                        if (msgBase == 0 && e.Op == Nd3022Op.DmaRead && e.Address != 0)
                            msgBase = e.Address; // first header read of this activate = the message base
                        string dir = e.Op == Nd3022Op.DmaRead ? "RD" : "WR";
                        long off = msgBase == 0 ? -1 : (long)e.Address - msgBase;
                        // CAUTION when reading this dump: offsets 7/8/9 (named
                        // N500A.hi/N500A.lo/STOPR here) are the ANSWER-record names and
                        // only mean that on a stop/answer. On a COMMAND message they are
                        // the command's own parameter slots - e.g. MICFU 17B 3DEPR uses
                        // HW 7 = context-cell INDEX and HW 10B-11B (offsets 8/9) = the
                        // 32-bit VALUE (microcode body 011533, listing lines 4957-4966).
                        // MEASURED 2026-08-18: the three real deposits print as
                        // 0/0800/0004, 0010/0000/0002, 0021/0800/0000 = P := 0x08000004,
                        // S1 := 2, ctx cell 33 := 0x08000000.
                        string name = off switch
                        {
                            0 => "LINK.hi",
                            1 => "LINK.lo",
                            N5MessageOffsets.N5STA => "N5STA",
                            N5MessageOffsets.SENDE => "SENDE",
                            N5MessageOffsets.X5CPU => "X5CPU",
                            N5MessageOffsets.X5ACT => "X5ACT",
                            N5MessageOffsets.MICFU => "MICFU",
                            N5MessageOffsets.N500A => "N500A.hi",
                            N5MessageOffsets.N500A_LO => "N500A.lo",
                            N5MessageOffsets.STOPR => "STOPR",
                            N5MessageOffsets.NUMPA => "NUMPA",
                            N5MessageOffsets.MCNO => "MCNO",
                            N5MessageOffsets.MSWMC => "MSWMC",
                            N5MessageOffsets.TRAPN => "TRAPN",
                            _ => off >= 0 && off < 64 ? $"+{off}" : $"@0x{e.Address:X6}"
                        };
                        TestContext.Out.WriteLine($"    {dir} {name,-8} = {e.Value:X4} ({Convert.ToString(e.Value, 8)}B)");
                        line++;
                        break;
                    }
                    case Nd3022Op.WriteStatus:
                        TestContext.Out.WriteLine($"    STATUS := 0x{e.Value:X4}");
                        line++;
                        break;
                }
            }
            if (bulkRun > 0)
                TestContext.Out.WriteLine(
                    $"    .... {bulkRun} bulk DMA words 0x{bulkFirst:X6}..0x{bulkLast:X6}");
            if (line >= 4000)
                TestContext.Out.WriteLine("  (conversation dump truncated at 4000 lines)");
        }

        /// <summary>Count the taken MICFU fetches in the trace: every DmaRead at
        /// message offset 6 (MICFU) after an activate. Returns the sequence.</summary>
        private List<ushort> MicfuSequence(List<Nd3022TraceEntry> t)
        {
            var seq = new List<ushort>();
            uint msgBase = 0;
            bool sawActivate = false;
            int headerReads = 0;
            for (int i = 0; i < t.Count; i++)
            {
                var e = t[i];
                if (e.Op == Nd3022Op.ResetActivate) { sawActivate = true; msgBase = 0; headerReads = 0; continue; }
                if (!sawActivate) continue;
                if (e.Op == Nd3022Op.DmaRead)
                {
                    if (msgBase == 0 && e.Address != 0) msgBase = e.Address;
                    if (msgBase != 0 && e.Address - msgBase == N5MessageOffsets.MICFU && headerReads == 0)
                    {
                        seq.Add(e.Value);
                        headerReads = 1; // one MICFU per header fetch; further offset-6 reads in the same walk are re-fetches
                    }
                    // A new header fetch within the same activate (queue walk) re-bases:
                    if (msgBase != 0 && e.Address - msgBase == 0 && headerReads == 1) headerReads = 0;
                }
            }
            return seq;
        }

        // ═══════════════════════════════════════════════════════════════════
        // GATE 2: LOAD-SWAPPER / START-SWAPPER through the real load rhythm
        // into the engine; the swapper reaches its first MON 377B announce.
        // GATE 3: SINTRAN's MICFU 24B write-back resumes the engine.
        // One boot serves both gates - the assertions are layered so a gate-2
        // failure reports before the gate-3 ones run.
        // ═══════════════════════════════════════════════════════════════════
        [Test]
        public void Gate2and3_StartSwapper_RealSintranMailboxConversation()
        {
            BootAndLogin();
            EnterMonitor();
            DumpEngineState("after @nd-500");

            // ARM THE CAPTURE BEFORE `status` (MEASURED CORRECTION 2026-08-18,
            // run `gate23-run1`): the first ND-500 command prints BOTH
            // "> Loading Control Store" AND "> Loading Swapper" - SINTRAN
            // auto-loads the swapper as part of that same first contact, so the
            // whole LOAD-SWAPPER wire sequence happens INSIDE `status`. The
            // previous harness armed the trace only afterwards and therefore
            // could never see the delivery messages; its "the swapper delivery
            // must use 14B RESIWR" assertion was judging an empty window.
            // Capture EVERY TAG-OUT strobe from first contact onwards - this is
            // the real SINTRAN mailbox conversation, the deliverable of the
            // milestone.
            var trace = new List<Nd3022TraceEntry>();
            _adapter.StrobeTrace = trace;

            // First command performs the CS download (see gate 1's note).
            int atStatus = ConsoleLength();
            Type("status");
            StepAssert(RunUntilAny(atStatus, 240_000, "N500:") >= 0, "status -> N500: (CS load inside)");
            DumpEngineState("after status");
            Assert.That(_adapter.EngineIdle, Is.True, "gate 1 precondition: engine idle after the CS load");
            TestContext.Out.WriteLine($"[gate2] strobes captured during `status` (CS + swapper auto-load) = {trace.Count}");

            // The swapper domain on this pack is named SWAPPER (functional
            // harness carve: nd-500-mon-j04.prog:1416, SWLOD 7B file arg).
            int atLoad = ConsoleLength();
            Type("load-swapper SWAPPER");
            int loadDone = RunUntilAny(atLoad, 240_000, "N500:");
            DumpEngineState("after load-swapper");

            int atStart = ConsoleLength();
            Type("start-swapper");
            int startDone = RunUntilAny(atStart, 240_000, "N500:");
            DumpEngineState("after start-swapper");

            // Give the machine a settle window so any post-start MON exchange
            // (announce -> 24B write-back -> resume) completes before capture.
            RunFor(10_000);
            DumpEngineState("after settle");

            _adapter.StrobeTrace = null;
            DumpConsole("gate2-3");
            var micfus = MicfuSequence(trace);
            var sb = new StringBuilder("[gate2] MICFU sequence: ");
            for (int i = 0; i < micfus.Count; i++) sb.Append(Convert.ToString(micfus[i], 8)).Append("B ");
            TestContext.Out.WriteLine(sb.ToString());
            DumpMailboxConversation(trace, "load+start swapper");

            // Did the engine ever see the swapper's own MON 377B announce? That
            // record - STOPR := MOCALL(1), MCNO := 377B - is what the microcode
            // WRITES BACK into the message when the swapper stops on its monitor
            // call, so it is the honest gate-2 success marker (the swapper really
            // ran and really announced), far stronger than "P != 0".
            bool sawAnnounce = false;
            uint annBase = 0;
            bool annStopr = false;
            for (int i = 0; i < trace.Count; i++)
            {
                var e = trace[i];
                if (e.Op == Nd3022Op.ResetActivate) { annBase = 0; annStopr = false; continue; }
                if (e.Op == Nd3022Op.DmaRead && annBase == 0 && e.Address != 0) annBase = e.Address;
                if (e.Op != Nd3022Op.DmaWrite || annBase == 0) continue;
                long o = (long)e.Address - annBase;
                if (o == N5MessageOffsets.STOPR && e.Value == 1) annStopr = true;
                if (o == N5MessageOffsets.MCNO && e.Value == 0xFF && annStopr) sawAnnounce = true;
            }

            // ── gate 2 assertions ──
            Assert.That(loadDone, Is.GreaterThanOrEqualTo(0), "LOAD-SWAPPER returned to N500:");
            Assert.That(startDone, Is.GreaterThanOrEqualTo(0), "START-SWAPPER returned to N500:");
            int resiwrCount = 0, deposits = 0;
            bool sawVersion = false, sawStart = false, sawConmc = false;
            for (int i = 0; i < micfus.Count; i++)
            {
                if (micfus[i] == 0x01 /* 1B 3RMICV version probe */) sawVersion = true;
                if (micfus[i] == 0x0C /* 14B RESIWR resident write */) resiwrCount++;
                if (micfus[i] == 0x0F /* 17B 3DEPR deposit one context cell */) deposits++;
                if (micfus[i] == 0x12 /* 22B - NO handler in 10611, answers 4 */ ||
                    micfus[i] == 0x13 /* 23B 3START */) sawStart = true;
                if (micfus[i] == 0x14 /* 24B 3MONCO continue-after-MON */) sawConmc = true;
            }
            TestContext.Out.WriteLine(
                $"[gate2] 14B RESIWR count = {resiwrCount}, 17B 3DEPR deposits = {deposits}, " +
                $"1B version = {sawVersion}, MON 377B announce written back = {sawAnnounce}");

            // ADJUDICATED AGAINST REAL SINTRAN (2026-08-18, carve answer
            // the ND500UC notes, CARVE-ANSWER-REAL-SINTRAN-VS-HARNESS-REPLIES-2026-08-18.md).
            // The old harness demanded 14B RESIWR here and FAILED - not because
            // SINTRAN skips RESIWR, but because it armed the capture AFTER `status`
            // and the whole delivery happens INSIDE `status`. With the window fixed,
            // the MEASURED conversation is:
            //   8 x 13B RESIRD, 44 x 14B RESIWR (program image to ND-500 0x0005A000
            //   upward + ONE data page to 0x00024800), 12B cache (parameter 147717B),
            //   21B 3WREG (44 cells), 20B 3RREG (53 cells), 1B 3RMICV,
            //   3 x 17B 3DEPR, 23B 3START, 24B 3MONCO.
            // 17B is NOT an unknown: MICFU dispatch slot 007636+15 = 007655 ->
            // `JMP 11533` (listing line 4015), body 011533-011544 (lines 4957-4966)
            // writes ONE context cell (MEMWR=1 at 011544); its twin 16B EXARG at
            // 007654 -> 011520 reads one back (011531/011532, no MEMWR). 20B/21B are
            // the block-scope twins of the same pair (011545 loops the 16B read sub).
            // The three deposits carry exactly the values TICK-MODEL milestone 10
            // recorded: index 0 (P) := 0x08000004, index 16 (S1) := 2 = PRIVILEGED,
            // index 33 (trap-enable cell) := 0x08000000.
            // The RESIWR check is deliberately ">= 1", not ">= 44": one boot is not
            // enough evidence to pin an exact count, and >= 1 already catches the
            // capture-window regression that made this test fail (it saw ZERO).
            Assert.That(resiwrCount, Is.GreaterThanOrEqualTo(1),
                "the swapper image must be delivered by 14B RESIWR messages (measured: 44)");
            // MICFU 1B (3RMICV, version probe) is NOT asserted. MEASURED across three
            // boots of the identical pack: present in run 2 (`… 20B 1B 17B 17B 17B …`),
            // ABSENT in run 3 (`… 20B 17B 17B 17B …`) with every other message, the
            // strobe count (55013) and the console text identical. SINTRAN caches the
            // microprogram version in its CPU-DF descriptor (VERSION / READ-CPU-TYPE
            // are documented as cached, no hardware access), so whether a given boot
            // re-probes is not something this window can guarantee. It is printed as a
            // measurement above instead of asserted - asserting it once cost a false
            // failure and that is exactly the mistake this fixture just corrected.
            Assert.That(deposits, Is.GreaterThanOrEqualTo(3),
                "START-SWAPPER must deposit the process-0 context cells (three MICFU 17B 3DEPR)");
            Assert.That(sawStart, Is.True, "START-SWAPPER must issue a start-class MICFU (22B/23B)");
            Assert.That(_adapter.Cpu.Regs.P, Is.Not.Zero,
                "the engine must have executed swapper macrocode (P advanced from 0)");
            Assert.That(sawAnnounce, Is.True,
                "the swapper must reach its MON 377B announce (STOPR := 1 MOCALL, MCNO := 377B) - " +
                "the real gate-2 marker");

            // ── gate 3 assertion: the first real reply ──
            Assert.That(sawConmc, Is.True,
                "SINTRAN must send MICFU 24B (continue after monitor call) - the real MON 377B reply write-back");
        }

        // ═══════════════════════════════════════════════════════════════════
        // GATE 4: KEEP DRIVING after START-SWAPPER.
        //
        // Gates 2-3 stop the moment the swapper's first work-loop MON 377B
        // announce has been answered once, so the only thing they prove is that
        // ONE round trip closes. This gate keeps the machine running and keeps
        // giving the ND-500 side something to do, then counts how many
        // announce -> MICFU 24B -> resume cycles actually complete and where
        // the engine ends up.
        //
        // WHY COMMANDS AND NOT JUST A LONGER PUMP: measured on the July pack
        // (gate 2/3 run 2026-08-18), the ten-second settle window after
        // START-SWAPPER advances the engine by 310 ticks out of 3.4 million -
        // the swapper is parked on its announce and SINTRAN has nothing to ask
        // it. That park is the CORRECT steady state, not a stall:
        //
        //   The swapper's work-request announce is the argc-4 MON 377B at PSEG
        //   1000101077 (`call $...377,$4,$1000225050,$1000440260,$1000440264,
        //   b.24`), and SINTRAN replies to it only through 5ACTSWAPPER - "here
        //   is a new work order" - with KFLIP = 0 and NUMPA = 6 (carved from
        //   the NPL nucleus MP-P2-N500.NPL:2884, written up in
        //   NDInsight, SINTRAN/ND500/CARVE-ANSWER-N5SWAP-FN5-SWAP-IN-2026-08-17.md
        //   addendum "the ND-100 reply protocol RESOLVED"). No ND-500 process =
        //   no work order = no reply, forever, by design. So "the engine keeps
        //   ticking on its own" is the WRONG gate; the right one is "every
        //   demand SINTRAN does raise is carried through to a closed round trip
        //   and back to the parked steady state".
        //
        // WHAT RAISES A DEMAND HERE: measured across two driven boots
        // (2026-08-18), none of STATUS / LIST-SWAP-FILE-INFO /
        // MEMORY-CONFIGURATION / LIST-SYSTEM-PARAMETERS / SET-ND-500-AVAILABLE
        // / GIVE- and TAKE-ND-500-PAGES reaches the swapper at all - they are
        // answered out of ND-100 tables (the engine advances 155 ticks per
        // command: the MICFU 1B version probe and nothing else). START-SWAPPER
        // does: three MICFU 17B context deposits, a 23B 3START, the swapper
        // runs ~270000 microwords, announces MON 377B, gets its MICFU 24B, runs
        // on and re-announces. That is the only real demand signal available on
        // this pack, so it is what the loop drives.
        //
        // WHY NOT AN ACTUAL ND-500 PROGRAM (the thing that would produce an
        // open-ended conversation): MEASURED on this pack, LIST-DOMAIN answers
        // "DESCRIPTION FILE ERROR: DESCRIPTION-FILE / NO SUCH FILE NAME" - user
        // SYSTEM has no description file, so there is not one domain to place
        // or run. Getting a domain onto the pack is the next milestone's work,
        // not this gate's.
        //
        // NOTE ON EVIDENCE (the double-counting rule): every trap/stop record
        // in this run was written BY OUR ENGINE, so this test can only measure
        // PROGRESS - how far the real conversation gets - never corroborate
        // that the engine's behaviour is right. Correctness evidence stays with
        // the listing and the differential oracle.
        // ═══════════════════════════════════════════════════════════════════
        [Test]
        public void Gate4_KeepDrivingAfterStartSwapper_MonRoundTripsContinue()
        {
            BootAndLogin();
            EnterMonitor();

            int atStatus = ConsoleLength();
            Type("status");
            StepAssert(RunUntilAny(atStatus, 240_000, "N500:") >= 0, "status -> N500: (CS + swapper auto-load inside)");

            int atLoad = ConsoleLength();
            Type("load-swapper SWAPPER");
            StepAssert(RunUntilAny(atLoad, 240_000, "N500:") >= 0, "LOAD-SWAPPER returned to N500:");

            int atStart = ConsoleLength();
            Type("start-swapper");
            StepAssert(RunUntilAny(atStart, 240_000, "N500:") >= 0, "START-SWAPPER returned to N500:");
            DumpEngineState("after start-swapper");
            long ticksAtStart = _adapter.Cpu.TickCount;

            // Arm the capture ONLY for the post-start conversation - everything
            // before this point is gate 2/3's territory and would swamp the
            // count with the 55k delivery strobes.
            var trace = new List<Nd3022TraceEntry>();
            _adapter.StrobeTrace = trace;

            // The drive loop. Each entry is one ND-500 monitor command typed at
            // N500:, followed by a pump window. An empty string means "just
            // keep the machine running" - the control measurement that shows
            // whether the conversation continues without new demand.
            string[] drive =
            {
                "",                         // control: quiescent window, no new demand
                "start-swapper",
                "",
                "start-swapper",
                "",
                "start-swapper",
                "",
                "start-swapper",
                "",                         // control again, after all the traffic
            };

            int roundTripsBefore = 0;
            for (int i = 0; i < drive.Length; i++)
            {
                if (drive[i].Length == 0)
                {
                    RunFor(10_000);
                }
                else
                {
                    int at = ConsoleLength();
                    Type(drive[i]);
                    // A command that this monitor build does not know still
                    // returns to N500: (with an error line), so a miss costs a
                    // console line, not a timeout. A command that wants MORE
                    // parameters puts up its own sub-prompt instead ("Domain
                    // name:"), and then the next command in the list would be
                    // eaten as that parameter - so a bare CR is sent to close
                    // any sub-prompt before giving up on the wait.
                    if (RunUntilAny(at, 60_000, "N500:") < 0)
                    {
                        Type("");
                        RunUntilAny(at, 60_000, "N500:");
                    }
                    RunFor(3_000);
                }
                CountMonRoundTrips(trace, out int announces, out int continues);
                TestContext.Out.WriteLine(
                    $"[gate4] after '{(drive[i].Length == 0 ? "(idle window)" : drive[i])}': " +
                    $"MON 377B announces={announces} MICFU 24B replies={continues} " +
                    $"closed round trips={Math.Min(announces, continues)} " +
                    $"engineTicks={_adapter.Cpu.TickCount} (+{_adapter.Cpu.TickCount - ticksAtStart} since start-swapper) " +
                    $"P=0x{_adapter.Cpu.Regs.P:X8} Mpc={Convert.ToString(_adapter.Cpu.State.Mpc, 8)}B " +
                    $"idle={_adapter.EngineIdle} S2=0x{_adapter.Cpu.Regs.S2:X}");
                roundTripsBefore = Math.Min(announces, continues);
            }

            _adapter.StrobeTrace = null;
            DumpConsole("gate4");
            DumpEngineState("gate4 end");

            var micfus = MicfuSequence(trace);
            var sb = new StringBuilder("[gate4] post-start MICFU sequence: ");
            for (int i = 0; i < micfus.Count; i++) sb.Append(Convert.ToString(micfus[i], 8)).Append("B ");
            TestContext.Out.WriteLine(sb.ToString());

            CountMonRoundTrips(trace, out int finalAnnounces, out int finalContinues);
            int closed = Math.Min(finalAnnounces, finalContinues);
            TestContext.Out.WriteLine(
                $"[gate4] TOTAL post-start: announces={finalAnnounces} continues={finalContinues} closed={closed}");

            // ── the gate ──
            // Several CONSECUTIVE round trips, no fatal error, and the swapper
            // back in its steady state (engine parked in the IDLE loop with S2
            // clear = no trap latched).
            //
            // MEASURED on the July pack 2026-08-18, and the mechanism is
            // deterministic - exactly ONE closed round trip per START-SWAPPER,
            // so the floor is the number of START-SWAPPER entries in `drive`.
            // Per cycle: 3 x MICFU 17B context deposits, MICFU 23B 3START, the
            // swapper executes ~269400 microwords (269483 / 269342 / 269328 /
            // 269483 over the four cycles), announces MON 377B at
            // P = 0x08008255, takes its MICFU 24B, runs on and RE-announces -
            // then parks, because the second announce is the work request no
            // 5ACTSWAPPER answers while the machine has no ND-500 process.
            // That is why announces is always 2 x closed here.
            Assert.That(closed, Is.GreaterThanOrEqualTo(4),
                "the swapper and SINTRAN must complete several consecutive MON round trips after START-SWAPPER");
            Assert.That(_adapter.Cpu.Regs.S2, Is.Zero,
                "no trap may be latched in S2 at the end of the driven conversation");
            Assert.That(_adapter.EngineIdle, Is.True,
                "the engine must be back in the IDLE loop (011014-011021B) - the swapper's steady state");
            Assert.That(roundTripsBefore, Is.EqualTo(closed),
                "the last idle window must not have left a half-open round trip");
        }

        // ═══════════════════════════════════════════════════════════════════
        // GATE 5: RUN A REAL USER .DOM ON THE MICROWORD ENGINE.
        //
        // Everything before this gate drives SINTRAN's OWN ND-500 code (the
        // swapper). This gate places and runs a real user program that Norsk
        // Data shipped: (SYSTEM)CPU-STAT:DOM, 38912 bytes, dated 1990-10-18,
        // Pascal source beside it at cpu-stat.pasc.
        // It makes ONE GetSystemInfo monitor call, prints ~12 lines with
        // writeln, then calls StopProgram - no console INPUT at all, so it
        // exercises the user-side MON round trip and terminal output with no
        // input path needed.
        //
        // WHY NO DESCRIPTION FILE IS NEEDED (settled; do not re-open):
        // cpu-stat is the NEW domain format. The old format was
        // :PSEG + :DSEG + :LINK plus an entry in DESCRIPTION-FILE:DESC written
        // by NLL; the new format is a single :DOM file holding everything -
        // "All information concerning a domain is stored in the domain file
        // itself, meaning that a description file is no longer necessary"
        // (ND Linker User Guide, ND-860289-2-EN:8499). Shown empirically too:
        // sintran_m.img is a production pack running four
        // :DOM domains with no description file anywhere on the volume. This
        // pack's own (SYSTEM)ND-500-MON-J:PROG is byte-identical to the carved
        // nd-500-mon-j04.prog, which carries the MON 60 handlers 160B
        // IN5SEGLOAD ("load/place one segment, NEW DOMAIN FORMAT") and 161B
        // INDFSYDOM ("define standard domain, NEW DOMAIN FORMAT").
        //
        // EVIDENCE RULE (the double-counting trap): every trap/stop record this
        // test can see was written BY OUR ENGINE, so this gate measures HOW FAR
        // the real program gets - it can never corroborate that the engine's
        // behaviour is correct. Correctness evidence stays with the microcode
        // listing and the differential oracle.
        //
        // Runs against BIGDISK0-L-CPUSTAT.IMG (see DomImagePath), never the
        // July baseline pack.
        // ═══════════════════════════════════════════════════════════════════
        [Test]
        /// <summary>
        /// GATE 5R - the SAME cpu-stat run, but on the FUNCTIONAL CpuND500 with
        /// its monitor calls forwarded to the REAL SINTRAN on the ND-100.
        /// Requires ND500UC_BOOT_REALCPU=1 (see Setup's third mode).
        /// </summary>
        /// <remarks>
        /// <para>
        /// WHY THIS EXISTS (Ronny, 2026-08-22): "i dont want the sintran MON
        /// emu, i want the c# nd500 cpu to forward the MON calls to nd100
        /// sintran as the micerocode was doing it". An earlier run of cpu-stat
        /// on the functional CPU used the C# <c>SintranEmulation</c> layer -
        /// our own code answered every monitor call, which proves the
        /// instruction stream and nothing about the MON path. This gate has no
        /// SintranEmulation anywhere: attaching the bridge disables it outright.
        /// </para>
        /// <para>
        /// WHAT IT ISOLATES. Everything on the ND-100 side stays real - SINTRAN,
        /// the 3022/5015, the 5MPM mailbox, the swapper, the domain load, the
        /// monitor calls. ONLY the ND-500 CPU changes. So if cpu-stat completes
        /// here and not on the microword engine, the fault is in the microword
        /// CPU and provably not in the interface, the swapper, the domain load
        /// or the MON path. The functional CPU also has no dispatch map at all,
        /// so this lane sidesteps all 691 reconstructed map rows.
        /// </para>
        /// <para>
        /// The command sequence is deliberately the SAME measured one gate 5
        /// uses - the page-size ladder and the swap-file name spellings are not
        /// guesses, they are what this pack was measured to accept (2026-08-18
        /// and 2026-08-19). Only the engine-specific diagnostics are dropped,
        /// because there is no microword engine on this lane to interrogate.
        /// </para>
        /// <para>
        /// NOT ASSUMED: whether the bridge can carry a whole domain end to end.
        /// The seven bridge fixtures that pass are unit-level, and the bridge
        /// still carries its OPEN 2026-07-20 caveat that the RIOM source-address
        /// agreement "may be coincidence". A failure here is a real result, not
        /// a broken test - it says the bridge lane does not yet do this.
        /// </para>
        /// </remarks>
        public void Gate5R_RealCpu_PlaceAndRunCpuStat_MonCallsGoToRealSintran()
        {
            if (_bridge == null)
            {
                Assert.Ignore("REAL-CPU lane only - set ND500UC_BOOT_REALCPU=1 to run this gate.");
            }

            BootAndLogin();

            // MOUNTING A VOLUME IS NOT ENOUGH - SINTRAN MUST ENTER ITS DIRECTORY. Measured:
            // place-domain resolved LED-B03 out of the description file and then failed with
            // "DIRECTORY NOT ENTERED" on (211160B03-XX-01D:FLOPPY-USER)LED-B03PSEG, because
            // the registry names a VOLUME and a USER, not a file. ENTER-DIRECTORY is what makes
            // that prefix resolvable.
            //
            // ALL THREE PARAMETERS ON ONE LINE, or the prompts eat the following commands.
            // Measured 2026-08-25: "ENTER-DIRECTORY <name>" alone stopped at "DEVICE NAME:",
            // which then swallowed the next console line ("nd-500") and answered
            // "NO SUCH DEVICE NAME" - the ND-500 monitor was never entered at all.
            //
            // Form (Ronny, 2026-08-25):  @ENTER-DIRECTORY ,,FLOPPY-DISC-1,<unit>
            //   param 1 = directory name, LEFT BLANK on purpose - SINTRAN reads the real name
            //             off the volume itself, so we never have to spell it correctly here;
            //   param 2 = device name. FLOPPY-DISC-1 is the legal spelling for floppy
            //             controller 1 (SINTRAN-Commands.md APPENDIX E, "STANDARD NAMES OF
            //             MASS STORAGE DEVICES"). SINTRAN accepts abbreviations, but the full
            //             name cannot be ambiguous, so we send it in full;
            //   param 3 = unit. FD0 -> 0, FD1 -> 1. Matches whatever AttachDeviceFile mounted.
            string floppyDir = Environment.GetEnvironmentVariable("ND500_FLOPPY_DIR");
            if (!string.IsNullOrWhiteSpace(floppyDir))
            {
                string floppyUnit = Environment.GetEnvironmentVariable("ND500_FLOPPY_UNIT");
                if (string.IsNullOrWhiteSpace(floppyUnit))
                {
                    floppyUnit = "0";
                }

                int atDir = ConsoleLength();
                // NO SPACE AFTER THE COMMAND NAME. Measured 2026-08-25: sending
                // "ENTER-DIRECTORY ,,FLOPPY-DISC-1,0" (with a space) answered
                // "AMBIGUOUS DEVICE NAME" - the space ALREADY separates command from
                // parameter 1, so the first comma then opens a SECOND empty parameter and
                // every argument shifts one slot right. The device name lands in the unit
                // slot and the device slot is left blank; a blank matches every device,
                // which is error 031B "Ambiguous device name" exactly as documented.
                // Comma straight after the command name keeps the three parameters aligned.
                Type("ENTER-DIRECTORY,,FLOPPY-DISC-1," + floppyUnit);
                RunUntilAny(atDir, 60_000, "@");

                // SINTRAN ANSWERS A GOOD ENTER-DIRECTORY WITH SILENCE, and silence is not
                // proof. Ask the machine to state what it actually has entered, so the log
                // carries the directory list rather than our inference from a bare prompt.
                // PARAMETERS ON THE LINE, for the same reason as the command above.
                // Measured 2026-08-25: a bare LIST-DIRECTORIES-ENTERED stops at
                // "DIRECTORY NAME:" and then "OUTPUT FILE:", and those two prompts ate the
                // following "nd-500" line - the identical failure the ENTER-DIRECTORY above
                // already cost us. Empty directory name = list them all, empty output file
                // = write to the terminal.
                // MEASURED 2026-08-26: THE TWO COMMAS ARE NOT ENOUGH - IT STILL PROMPTS.
                // The comment above predicted that an empty second parameter would mean "write to
                // the terminal", but the console says otherwise:
                //     @LIST-DIRECTORIES-ENTERED,,
                //     OUTPUT FILE: nd-500
                //     NO SUCH FILE NAME
                // A TRAILING comma is not taken as an empty parameter, so only the directory name
                // was supplied, SINTRAN asked for the output file, and it ate the following
                // "nd-500" line - the very failure the commas were added to prevent. The ND-500
                // monitor was then never entered and the whole run died five minutes later with
                // nothing to show for it.
                //
                // Rather than guess at the right number of commas, ANSWER THE PROMPT WE CAN SEE:
                // wait for "OUTPUT FILE:" and send an empty line to take the default. If the
                // command ever stops prompting, the wait simply times out and costs one pause.
                int atList = ConsoleLength();
                Type("LIST-DIRECTORIES-ENTERED,,");
                if (RunUntilAny(atList, 20_000, "OUTPUT FILE:") >= 0)
                    Type("");
                RunUntilAny(atDir, 60_000, "@");

                TestContext.Out.WriteLine("----- [gate5R] ENTER-DIRECTORY console -----");
                TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atDir, ConsoleText().Length)));
            }

            // SINTRAN-LEVEL SETUP BEFORE @ND-500, ENV-DRIVEN.
            //
            // WHY THIS EXISTS: LED-FORTRAN-A01 does NOT decide its own terminal type - it
            // asks SINTRAN. Ronny (2026-08-26): "led needs you to set terminal type, try
            // set-t-t,,93 for tdv or set-t-t,,6 for vt100. You need to run this as a sintran
            // command before you start nd-500-mon."
            //
            // That explains the measured behaviour we had been misreading. LED prints its
            // whole type table and then "Terminal type ", and answering with a number FROM
            // ITS OWN LIST (36 = Tandberg TDV 2215) still came back "THIS TERMINAL TYPE IS
            // UNKNOWN". The value was never the problem: the terminal SINTRAN reports has to
            // be set at the SINTRAN level, before the program is ever placed.
            //
            // ND500_SINTRAN_PRE is a |-separated list of SINTRAN commands, each typed and
            // waited on the "@" prompt. Kept as a PARAMETER rather than a hardcoded
            // SET-TERMINAL-TYPE so the next program can ask for something else without a
            // rebuild - and so the console record shows exactly what was sent.
            //
            // GOTCHA (already paid for twice on this lane): a PROMPTING SINTRAN command eats
            // the NEXT scripted line as its answer. Put the parameters on the line, with the
            // commas, exactly as ENTER-DIRECTORY and LIST-DIRECTORIES-ENTERED above do.
            {
                string preCmds = Environment.GetEnvironmentVariable("ND500_SINTRAN_PRE");
                if (!string.IsNullOrWhiteSpace(preCmds))
                {
                    string[] pre = preCmds.Split(new char[] { (char)124 });
                    int atPre = ConsoleLength();
                    for (int pi = 0; pi < pre.Length; pi++)
                    {
                        string cmd = pre[pi].Trim();
                        if (cmd.Length == 0) continue;
                        int atOne = ConsoleLength();
                        TestContext.Out.WriteLine($"[gate5R] SINTRAN-PRE[{pi}] -> {cmd}");
                        Type(cmd);
                        // SINTRAN answers a good command with silence and a fresh "@", so the
                        // prompt is the only completion signal. A miss is NOT fatal here - the
                        // console dump below is what tells us whether it was accepted.
                        if (RunUntilAny(atOne, 60_000, "@") < 0)
                            TestContext.Out.WriteLine($"[gate5R] SINTRAN-PRE[{pi}] no '@' within 60s");
                    }
                    TestContext.Out.WriteLine("----- [gate5R] SINTRAN-PRE console -----");
                    TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atPre, ConsoleText().Length)));
                }
            }

            EnterMonitor();

            // First ND-500 command performs the CS download and the swapper
            // auto-load inside itself (gate 2's measured note).
            int atStatus = ConsoleLength();
            Type("status");
            StepAssert(RunUntilAny(atStatus, 240_000, "N500:") >= 0, "status -> N500:");

            DumpRealCpuState("after status");
            DumpSwapperGates("after status");

            // ── THE LOAD-SWAPPER WINDOW. Every step below prints the CPU state
            // AND the console reply, so the exact command that kills the
            // swapper is named rather than inferred. MEASURED 2026-08-22: this
            // lane dies with "ND-500(0) error: Fatal error from Swapper, ERROR
            // CODE 200B" and "CPU locked" - but the first run could not tell
            // whether the fatal came from LOAD-SWAPPER, START-SWAPPER or the
            // first GIVE-N500-PAGES, because they were only distinguishable by
            // interleaved console text.
            int atLoad = ConsoleLength();
            Type("load-swapper SWAPPER");
            bool loadOk = RunUntilAny(atLoad, 240_000, "N500:") >= 0;
            TestContext.Out.WriteLine("----- [gate5R] LOAD-SWAPPER console -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atLoad, ConsoleText().Length)));
            DumpRealCpuState("after load-swapper");
            DumpSwapperGates("after load-swapper");
            DumpRealCpuTrace("after load-swapper");
            StepAssert(loadOk, "LOAD-SWAPPER returned to N500:");

            int atStart = ConsoleLength();
            Type("start-swapper");
            bool startOk = RunUntilAny(atStart, 240_000, "N500:") >= 0;
            TestContext.Out.WriteLine("----- [gate5R] START-SWAPPER console -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atStart, ConsoleText().Length)));
            DumpRealCpuState("after start-swapper");
            DumpSwapperGates("after start-swapper");
            DumpRealCpuTrace("after start-swapper");
            StepAssert(startOk, "START-SWAPPER returned to N500:");

            // Pages, then a swap file - both by the measured ladders (gate 5).
            string[] pageAsks = { "1000B", "400B", "100B", "40B", "10B" };
            string acceptedPages = "none";
            for (int i = 0; i < pageAsks.Length && acceptedPages == "none"; i++)
            {
                int at = ConsoleLength();
                Type("give-n500-pages " + pageAsks[i]);
                if (RunUntilAny(at, 120_000, "N500:") < 0) { Type(""); RunUntilAny(at, 60_000, "N500:"); }
                string one = ConsoleText().Substring(Math.Min(at, ConsoleText().Length));
                TestContext.Out.WriteLine($"----- [gate5R] GIVE-N500-PAGES {pageAsks[i]} console -----");
                TestContext.Out.WriteLine(one);
                DumpRealCpuState($"after give-n500-pages {pageAsks[i]}");
                if (i == 0)
                {
                    // Only the FIRST ask gets a trace dump - if the swapper is
                    // already dead the later asks add nothing but noise, and
                    // 4000 lines x 5 is unreadable.
                    DumpRealCpuTrace("after first give-n500-pages");
                }
                if (!one.Contains("error") && !one.Contains("ERROR")) acceptedPages = pageAsks[i];
            }
            TestContext.Out.WriteLine($"[gate5R] ND-500 pages accepted at: {acceptedPages}");

            string[] swapNames = { "SWAP-FILE:DATA", "SWAP-FILE", "(SYSTEM)SWAP-FILE:DATA" };
            string acceptedSwap = "none";
            for (int i = 0; i < swapNames.Length && acceptedSwap == "none"; i++)
            {
                int at = ConsoleLength();
                Type("define-swap-file " + swapNames[i]);
                if (RunUntilAny(at, 120_000, "N500:") < 0) { Type(""); RunUntilAny(at, 60_000, "N500:"); }
                string one = ConsoleText().Substring(Math.Min(at, ConsoleText().Length));
                if (!one.Contains("error") && !one.Contains("ERROR") && !one.Contains("NO SUCH"))
                    acceptedSwap = swapNames[i];
            }
            TestContext.Out.WriteLine($"[gate5R] swap file accepted as: {acceptedSwap}");

            // CONNECT A FILE TO A PROGRAM FILE NUMBER, BEFORE THE DOMAIN RUNS.
            //
            // WHY THIS EXISTS. A domain can be linked with a data segment carrying the loader's
            // "F" attribute - ND-60.136.04A section 6.2.1: "File as segment. The data segment
            // will at execution time be assigned to a file through the FSCNT call (MON 412B)."
            // Such a program does not open that file itself; it expects the file number to be
            // open ALREADY, and the operator is the one who opens it.
            //
            // MEASURED 2026-08-27: LED-FORTRAN-A01 starts, initialises the screen, and then
            // calls MON 412B FSCNT with fno=64 - a file it never opened. Its own MON 50B OPEN
            // of DDBTABLES-E09 was answered with 65, which says 64 was expected to be taken
            // already. Nothing had connected it, and the run died with NO SUCH PAGE.
            //
            // 64 decimal is 100 octal, the BOTTOM of the connect range: SINTRAN's CONNECT-FILE
            // documents "a logical device number (octal value, 100-177)" and the PLANC manual
            // gives FSCNT's fno the same span as 64-127 decimal. The two agree, which is why
            // 64 is the number a program asks for first.
            //
            // Access modes, from OPEN-FILE: WE 0, R 1, WX 2, RX 3, RW 4, WA 5, WC 6, RC 7,
            // D 8, DC 9, WRITE 10 (the system picks). Unset by default so every existing gate
            // is untouched; set ND500_OPEN_FILE to the whole argument string, e.g.
            //   ND500_OPEN_FILE=(SCRATCH)SCRATCH02,100,WX
            // SEVERAL SPELLINGS IN ONE BOOT, separated by ';'. A boot on this lane costs about
            // nine minutes, and "which spelling of the file name does the monitor accept" is a
            // question with several candidate answers and no way to reason between them - the
            // manual gives one form and the monitor may want another. Testing one per boot is
            // how an afternoon disappears. Each entry is sent as a whole monitor command line,
            // so the list can mix OPEN-FILE with anything else worth asking at the N500: prompt.
            string openFileSpec = Environment.GetEnvironmentVariable("ND500_OPEN_FILE");
            if (!string.IsNullOrWhiteSpace(openFileSpec))
            {
                string[] monitorCommands = openFileSpec.Split(';');
                for (int c = 0; c < monitorCommands.Length; c++)
                {
                    string one = monitorCommands[c].Trim();
                    if (one.Length == 0) continue;

                    int atOpen = ConsoleLength();
                    Type(one);
                    // CR THROUGH PROMPTS (2026-09-12): a prompting N500: command like
                    // SET-SYSTEM-PARAMETERS asks ~7 params one-per-line (NO-OF-PHYSICAL-SEGMENTS,
                    // CLEAN-SEGMENT-N-PF, SWAPOUT-SEGMENT-N-PF, MAX-PAGES-FIXED, ...), each showing
                    // its default; it ignores inline commas. A single trailing CR could not clear
                    // them and the next command got eaten as a prompt answer. Send empty lines
                    // (accept default) until the N500: prompt returns, bounded so a genuinely stuck
                    // command still ends the loop rather than hanging.
                    if (RunUntilAny(atOpen, 60_000, "N500:") < 0)
                    {
                        for (int cr = 0; cr < 16 && RunUntilAny(ConsoleLength(), 8_000, "N500:") < 0; cr++)
                            Type("");
                    }
                    TestContext.Out.WriteLine("----- monitor command: " + one + " -----");
                    TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atOpen, ConsoleText().Length)));
                }
            }

            int atPlace = ConsoleLength();
            // WHICH DOMAIN. Default CPU-STAT so the measured gate is unchanged, but
            // overridable so the SAME lane can be pointed at any of the other FraTor DOMs
            // (NC-A06, PLANC-500, CAT-CAT5, CODE-COVERAGE, AUTOMAKE-500, ...) without a
            // second copy of this fixture. ND500_DOMAIN names the domain, ND500_EXPECT the
            // string its output must contain - CPU-STAT prints "Sintran III", every other
            // program prints something else, and asserting on the wrong banner would report
            // a working program as a failure.
            string domainName = Environment.GetEnvironmentVariable("ND500_DOMAIN");
            if (string.IsNullOrWhiteSpace(domainName)) domainName = "CPU-STAT";
            Type("place-domain " + domainName);
            if (RunUntilAny(atPlace, 240_000, "N500:") < 0) { Type(""); RunUntilAny(atPlace, 120_000, "N500:"); }
            TestContext.Out.WriteLine("----- PLACE-DOMAIN console -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atPlace, ConsoleText().Length)));
            // STALE AS OF 2026-09-05 - this used to say "PLACE-DOMAIN is where the
            // lane now stops: ND-500-MON prints NOT KNOWN TRAP / at program address:
            // 5  400B", with a long argument about whether we post the wrong trap
            // number or trap in the wrong place. NEITHER LANE STOPS HERE ANY MORE, so
            // that whole line of reasoning was about a symptom that no longer exists
            // and would send the next reader chasing it.
            //
            // Measured since: the MICROWORD lane runs past PLACE-DOMAIN, executes
            // 300,540 instructions and dies much later, at the trap handler's RETT,
            // with the restored register block reading F0F0F0F0
            // (ND500UC\docs\B1-CPUSTAT-GETB-WALL-CLEARED-2026-09-04.md). The
            // FUNCTIONAL lane runs cpu-stat to completion and prints its report -
            // twice, byte-identical, no NOT KNOWN TRAP and no illegal instruction.
            //
            // That pairing is what this test was built for, and it now holds: the two
            // lanes share the 3022/5015, the mailbox, the swapper, the domain load
            // and the MON path, and only the CPU differs. cpu-stat completing on one
            // and failing on the other places the RETT fault in the MICROWORD CPU and
            // rules out the interface, the swapper, the domain load and the MON path.
            //
            // The gates below still print the trap number and PC in this window,
            // which is worth keeping - it is where a regression would first show.
            DumpSwapperGates("after place-domain");
            // DID THE DOMAIN ACTUALLY ARRIVE? The 7-argument MON 377B in the exchange log
            // reads as the domain's disk transfer - function 2, 10 pages, into ND-500
            // PHYSICAL 0x0026B000, from block 0x11048, unit 2 - and its answer carries an
            // empty write-back. K=0 is NOT the failure signal here: Ifkret.cs returns early
            // only when K is SET, so K=0 means "no error" and the swapper is right to carry
            // on. That leaves exactly one thing worth measuring, and it is the destination
            // memory itself rather than any inference from the log:
            //   content at 0x0026B000 -> the transfer happened, the fault is downstream
            //   fill    at 0x0026B000 -> the transfer never landed, and THAT is the defect
            DumpRealCpuTrace("after place-domain");

            int atRun = ConsoleLength();
            // DUMP EVEN IF THE RUN THROWS. A fatal ND-500 trap propagates as a CPUException
            // all the way out through the ND-100's IOXT, so without this the test dies here
            // and the "after run" gates below never execute - which is precisely why the RUN
            // phase's MON-call log went unseen while every earlier phase printed fine. The
            // faulting write-back IS recorded (the log line is written before the store); it
            // was only ever the dump that never got reached.
            // WRITE TRAIL OVER BOTH MAILBOX MESSAGE BLOCKS, armed for the RUN phase only.
            // WHY HERE AND NOT WHERE THE OTHER MpmTrace SETUP LIVES: that one is inside
            // Gate5_PlaceAndRunCpuStatDomain_UserProgramExecutes, a DIFFERENT test. Setting
            // ND500UC_WATCH_MON422=1 therefore armed nothing in THIS lane and dumped nothing,
            // and reading "no writes recorded" from that would have been a scope-limited zero
            // about a probe that was never switched on - the same error shape three times over
            // in this investigation (2026-08-25).
            //
            // 512 bytes from 0x00420D30 spans SWMSG (0xD30..0xE2F) AND the requester block
            // (0xE30..0xF2F); they are exactly 0x100 apart. That matters because the swapper-
            // side fields are NOT in the requester block: SWPFU=0o101, SWPST=0o103,
            // HSWPI=0o104, SWPIN=0o105 all live in SWMSG, written as `X:=SWMSG; *AAX SWPST;
            // STATX` (MP-P2-N500.NPL:145054). Writes only - reads would flush the ring.
            //
            // The question this answers is WHO STAMPS, which no read-based sample can reach:
            // TRAPDECODER packs TRAPN (MSWPFAULT<<8|0o46) and 5ACTSWAPPER strips it back to
            // the low byte at 145047, both inside ONE ND-100 activation with no ND-500 MON
            // 377B in between - so a per-call sample can never see the packed 0x0A26 no
            // matter what happens. Per-entry PC and thread id also separate SINTRAN writing
            // SWPST as the activation REASON from the swapper writing it back as a STATUS.
            // RING SIZE [ND500_MPMWATCH_CAP, decimal entries]. The trace is BYTE-granular, so
            // a window that spans a whole 2048-byte page frame fills 8192 slots during a single
            // fill pass and rolls the interesting tail away. Widening the window is what makes
            // two far-apart addresses comparable by SEQUENCE - which is the only way to order a
            // page-table write against an access to the frame it points at - so the ring has to
            // grow with the window.
            int mpmCap = 8192;
            string mpmCapText = Environment.GetEnvironmentVariable("ND500_MPMWATCH_CAP");
            if (!string.IsNullOrWhiteSpace(mpmCapText) && int.TryParse(mpmCapText.Trim(), out int mpmCapParsed) && mpmCapParsed > 0)
                mpmCap = mpmCapParsed;
            _nd500if.MpmTrace.SetCapacity(mpmCap);
            _nd500if.MpmTrace.Label = "both-messages";
            _nd500if.MpmTrace.CaptureReads = false;
            // WINDOW IS ENV-SELECTABLE so a different question does not need a rebuild.
            // ND500_MPMWATCH="<baseHex>,<lenDec>"; default = both mailbox message blocks.
            //
            // THE PST IS THE OTHER WINDOW WORTH ASKING FOR, and it needs an address
            // conversion: PSTP is ND-500 PHYSICAL 0x00035000 (page 0o152), and ND-500
            // physical 0 IS ND-100 byte 0x00420000 (N500: MEMORY-CONFIGURATION: ND-500 addr 0
            // = ND-100 page 004100 = word 010200000). So the PST is at ND-100 0x00455000 and
            // ND500 halfword entry N is at 0x00455000 + N*2 - entry 11 = 0x00455016.
            //
            // WHY THIS MATTERS (2026-08-25): RESIWR was the WRONG INSTRUMENT for "is the page
            // paged in". LSWPAGE (MP-P2-N500.NPL:136112, "Disk I/O") moves pages by DISC DMA
            // through the QP5SW queue element and M5TRANS - NOT by a 13B/14B mailbox copy. A
            // healthy page-in leaves the RESIWR counter untouched, so "RESIWR total is 44 and
            // never moves" distinguishes NOTHING. Two 5RDTRANSFER returns were already
            // measured taking the "Transfer ok" arm, i.e. transfers DO complete. The open
            // question is whether the arrived page is ever MAPPED - that is a PST write.
            {
                uint wBase = 0x00420D30, wLen = 512;
                string wSpec = Environment.GetEnvironmentVariable("ND500_MPMWATCH");
                if (!string.IsNullOrWhiteSpace(wSpec))
                {
                    string[] wp = wSpec.Split(',');
                    if (wp.Length == 2
                        && uint.TryParse(wp[0].Trim().Replace("0x", "").Replace("0X", ""),
                               System.Globalization.NumberStyles.HexNumber,
                               System.Globalization.CultureInfo.InvariantCulture, out uint pb)
                        && uint.TryParse(wp[1].Trim(), out uint pl) && pl > 0)
                    {
                        wBase = pb; wLen = pl;
                    }
                    else
                    {
                        TestContext.Out.WriteLine($"[gate5R] ND500_MPMWATCH='{wSpec}' NOT PARSED - using default");
                    }
                }
                // READS TOO [ND500_MPMWATCH_READS=1]. A window that records only writes cannot
                // tell "nothing wrote here" from "the window is aimed at the wrong address" -
                // both print zero lines. Capturing reads gives the measurement its own POSITIVE
                // CONTROL: if the ND-500 is demonstrably reading these bytes and nothing is
                // writing them, the silence is a fact about the machine and not about the knob.
                bool watchReads = Environment.GetEnvironmentVariable("ND500_MPMWATCH_READS") == "1";
                _nd500if.MpmTrace.CaptureReads = watchReads;
                TestContext.Out.WriteLine($"[gate5R] MPM window 0x{wBase:X8} +{wLen} writes=on reads={(watchReads ? "on" : "off")}");
                _nd500if.MpmTrace.EnableWindow(wBase, wLen);
            }
            try
            {
                // RUN BUDGET IS ENV-TUNABLE (ND500_RUNMS, default 300000).
                // 2026-08-25: once the trap-continue X5CPU guard landed, cpu-stat actually
                // RUNS and demand-pages: 1056 faults serviced with K=0, faulting instruction
                // pc=0x08004022 stepping addr by exactly 0x800 (one 2048-byte page) across
                // segment 5 from 0x280E8000 to 0x280FF800. That is a working page-in walk, not
                // a loop - but 47+ pages of emulated demand paging does not finish inside 300s,
                // so the phase timed out mid-walk and the report was never reached. The budget
                // is a HARNESS limit being mistaken for a failure; make it adjustable rather
                // than reading "no output" as "the program is broken".
                int runMs = 300_000;
                {
                    string rs = Environment.GetEnvironmentVariable("ND500_RUNMS");
                    if (!string.IsNullOrWhiteSpace(rs) && int.TryParse(rs.Trim(), out int rv) && rv > 0)
                        runMs = rv;
                }
                TestContext.Out.WriteLine($"[gate5R] RUN budget {runMs} ms");
                Type("run");

                // FEED THE PROGRAM ITS INTERACTIVE INPUT.
                //
                // A real DOM is not a batch job. LED-FORTRAN-A01 opens its terminal-type table,
                // prints the menu and then BLOCKS on "Terminal type " - so waiting for the "N500:"
                // monitor prompt alone can never succeed, and the run looks like a hang when the
                // program is in fact working perfectly and waiting for a human.
                //
                // ND500_INPUT is a |-separated list of lines to send, in order. Each is sent after
                // the console has stopped growing, which is the only reliable "it is waiting for me"
                // signal available here - there is no prompt string common to every program, and
                // matching on one program's prompt text would silently not fire for the next.
                string domInput = Environment.GetEnvironmentVariable("ND500_INPUT");
                if (!string.IsNullOrWhiteSpace(domInput))
                {
                    string[] lines = domInput.Split(new char[] { (char)124 });

                    // ABSORB THE COMMAND ECHO FIRST.
                    //
                    // Type("run") makes SINTRAN echo "run", and that echo is console GROWTH. The
                    // per-input "has the program spoken yet" test cannot tell it from real program
                    // output, so without this the very first input fires on the echo - measured
                    // twice: LED received its "36" before the terminal-type menu existed and
                    // answered "THIS TERMINAL TYPE IS UNKNOWN".
                    //
                    // One settle here consumes the echo, so the loop below starts from a console
                    // that is quiet and already contains everything the COMMAND produced. After
                    // this, any further growth is the PROGRAM talking.
                    {
                        int echoStable = 0;
                        int echoLast = ConsoleLength();
                        for (int poll = 0; poll < 60 && echoStable < 4; poll++)
                        {
                            RunUntilAny(ConsoleLength(), 500, "\u0000NEVER\u0000");
                            int now = ConsoleLength();
                            echoStable = (now == echoLast) ? echoStable + 1 : 0;
                            echoLast = now;
                        }
                        TestContext.Out.WriteLine($"[gate5R] command echo absorbed, console={ConsoleLength()}");
                    }
                    // UNCONDITIONAL DELAY, WHEN ASKED FOR. ND500_INPUT_AFTER_MS runs the machine
                    // for a fixed span and then sends, with no attempt to decide whether the
                    // program is "ready".
                    //
                    // WHY IT EXISTS: both readiness detectors have now failed on LED, in
                    // different ways, and each failure cost a 20-minute run.
                    //   stall-poll   "INPUT[0] SKIPPED - program never produced output"
                    //   prompt wait  "prompt 'LED:' NOT seen within budget, console=1531"
                    // In BOTH the end-of-run dump then showed LED's complete home screen, so the
                    // program was fine and the detector was wrong. Worse, the difference is
                    // reproducible in the other direction too: with ND500_INPUT unset LED draws
                    // normally, so the detection machinery is perturbing the very run it is
                    // watching - the same failure shape as a probe that faults the guest.
                    //
                    // A fixed delay cannot be fooled by either. It is cruder and it is honest:
                    // if the program has not spoken by then, the input goes into the void and the
                    // console dump shows exactly that, instead of a detector reporting a state the
                    // machine was never in.
                    string afterMsText = Environment.GetEnvironmentVariable("ND500_INPUT_AFTER_MS");
                    if (!string.IsNullOrWhiteSpace(afterMsText)
                        && int.TryParse(afterMsText.Trim(), out int afterMs) && afterMs > 0)
                    {
                        TestContext.Out.WriteLine($"[gate5R] unconditional input delay {afterMs} ms");
                        RunFor(afterMs);
                        TestContext.Out.WriteLine($"[gate5R] delay done, console={ConsoleLength()}");

                        for (int li = 0; li < lines.Length; li++)
                        {
                            TestContext.Out.WriteLine($"[gate5R] INPUT[{li}] sending: {lines[li]}");
                            Type(lines[li]);
                            RunFor(20_000);
                            TestContext.Out.WriteLine($"[gate5R] INPUT[{li}] sent, console={ConsoleLength()}");
                        }

                        // Skip the detector-driven path entirely - the two are alternatives.
                        lines = new string[0];
                    }

                    for (int li = 0; li < lines.Length; li++)
                    {
                        // PROMPT WAIT REPLACES THE SETTLE - IT MUST NOT FOLLOW IT.
                        //
                        // The settle block below ends in "if (!hasSpoken) { SKIPPED; break; }".
                        // Placing the prompt wait AFTER that meant the break fired first and the
                        // wait was never reached: a 26-minute run reported INPUT[0] SKIPPED with
                        // ND500_PROMPT set and honoured. Order matters more than the mechanism.
                        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ND500_PROMPT")))
                        {
                        // IF A PROMPT STRING IS GIVEN, WAIT FOR IT INSTEAD OF POLLING FOR A STALL.
                        //
                        // Stall-polling was the wrong instrument here. It burns WALL CLOCK in
                        // 500ms slices waiting for EMULATED progress, and LED needs a long stretch
                        // of stepping before it prints its menu - so the cap either expires early
                        // (reported "never produced output" with the prompt about to appear) or is
                        // set high enough to blow the outer timeout. Two runs died at EXIT=124
                        // that way, which surfaces as "test host process crashed" and reads like an
                        // emulator fault.
                        //
                        // RunUntilAny returns AS SOON AS the text appears, so it costs only the
                        // time actually needed. Generality is preserved by making the prompt a
                        // PARAMETER (ND500_PROMPT) rather than hardcoding one program's wording -
                        // the objection to prompt-matching was never the technique, it was baking
                        // in a string that would silently not fire for the next program.
                        string promptText = Environment.GetEnvironmentVariable("ND500_PROMPT");
                        if (!string.IsNullOrWhiteSpace(promptText))
                        {
                            // BUDGET MUST COVER THE PROGRAM'S TIME-TO-FIRST-PROMPT, and that is
                            // EMULATED time. MEASURED: LED produced NOTHING in 240s of stepping
                            // (console stuck at 1428 from the echo boundary right through the
                            // wait); in the runs where its menu did appear it had the full 420-600s
                            // run budget. A prompt wait costs only the time actually needed - it
                            // returns the instant the text shows - so the budget should be generous
                            // rather than tuned.
                            // SEARCH FROM THE COMMAND, NOT FROM NOW. THIS WAS THE BUG.
                            //
                            // RunUntilAny only ever looks at console text AFTER the offset it
                            // is given. Passing ConsoleLength() means "text that has not been
                            // printed yet" - so a prompt the program had ALREADY printed could
                            // never match, and a 600s wait expired against a console that had
                            // been sitting on "Terminal type " the whole time.
                            //
                            // MEASURED (run led42): the wait reported 'Terminal type' NOT seen
                            // with console frozen at 1428 chars for the entire budget, and the
                            // end-of-run console dump then showed the full terminal-type table
                            // and the prompt sitting inside those very 1428 characters. The
                            // instrument was reading the wrong clock, not the machine being
                            // slow - the same failure shape as the settle loop it replaced.
                            //
                            // atRun is the console length from just before Type("run"), so the
                            // window covers everything the RUN produced, echo included. A false
                            // match on the echo is not possible for a real prompt string.
                            int atWait = atRun;
                            // BUDGET IS ENV-TUNABLE [ND500_PROMPTMS], and it has to be.
                            // The 600s constant was sized for LED. LINKER-B01 needs longer to
                            // reach its banner, so the wait expired, the input was WITHHELD, and
                            // the console then showed the banner anyway - a program reported as
                            // "never prompted" that had prompted, just after we stopped looking.
                            // Worse, the wait had eaten the whole ND500_RUNMS budget by then, so
                            // raising the RUN budget alone could never have fixed it.
                            int promptMs = 600_000;
                            {
                                string pms = Environment.GetEnvironmentVariable("ND500_PROMPTMS");
                                if (!string.IsNullOrWhiteSpace(pms) && int.TryParse(pms.Trim(), out int pv) && pv > 0)
                                    promptMs = pv;
                            }
                            int hit = RunUntilAny(atWait, promptMs, promptText);
                            TestContext.Out.WriteLine(hit >= 0
                                ? $"[gate5R] prompt '{promptText}' seen, console={ConsoleLength()}"
                                : $"[gate5R] prompt '{promptText}' NOT seen within budget, console={ConsoleLength()}");

                            // NEVER SEND INTO A PROGRAM THAT HAS NOT PROMPTED.
                            //
                            // The whole early-input class of bug came from typing before the
                            // program was ready - LED read "36" as garbage and answered "THIS
                            // TERMINAL TYPE IS UNKNOWN". If the prompt never appeared, the honest
                            // outcome is to send nothing and let the console show why, rather than
                            // to fire blind and produce a misleading rejection that looks like the
                            // VALUE was wrong when the TIMING was.
                            if (hit < 0)
                            {
                                TestContext.Out.WriteLine($"[gate5R] INPUT[{li}] WITHHELD - prompt never appeared");
                                break;
                            }
                        }
                        }
                        else
                        {
                        // Settle: wait until the program has SPOKEN and then gone quiet.
                        //
                        // REQUIRING GROWTH FIRST IS THE WHOLE POINT. A bare "console stopped
                        // growing" test fires during the boot/place phase, before the program has
                        // printed anything - measured: LED got its "36" BEFORE its terminal-type
                        // menu appeared, read it as garbage, and answered "THIS TERMINAL TYPE IS
                        // UNKNOWN" twice. A stall that has never been preceded by output is not a
                        // prompt; it is a program that has not started talking yet.
                        //
                        // Still no prompt-string matching: there is no prompt text common to every
                        // program, and matching one program's wording would silently not fire for
                        // the next. Grown-then-quiet is the program-agnostic version of the same
                        // signal.
                        int stableFor = 0;
                        int lastLen = ConsoleLength();
                        bool hasSpoken = false;
                        // CAP TIGHTLY. When a program answers an input and then says nothing more, hasSpoken never goes true and this loop burns its ENTIRE cap doing nothing. At 900 polls x 500ms that is 450s PER INPUT - three inputs pushed a run past the outer timeout and the host was killed mid-test (EXIT=124), which surfaces as "test host process crashed" and looks like an emulator fault. 100 polls = 50s is ample for a program that is going to speak at all.
                        // CAP MUST EXCEED THE PROGRAM'S STARTUP TIME, NOT JUST ITS PAUSE.
                        // MEASURED: after the echo settles at 1428 chars, LED takes MORE
                        // THAN 50s of stepping before it prints its terminal-type menu.
                        // A 100-poll (50s) cap expired first and reported "program never
                        // produced output" while the program was merely still starting -
                        // and "fixing" that by skipping the growth test sent the input
                        // BEFORE the prompt existed, which is the original bug.
                        // 600 polls = 300s, well inside the outer run budget.
                        for (int poll = 0; poll < 600 && !(hasSpoken && stableFor >= 4); poll++)
                        {
                            RunUntilAny(ConsoleLength(), 500, "\u0000NEVER\u0000");
                            int now = ConsoleLength();
                            if (now != lastLen) { hasSpoken = true; stableFor = 0; }
                            else { stableFor++; }
                            lastLen = now;
                        }
                        if (!hasSpoken)
                        {
                            TestContext.Out.WriteLine($"[gate5R] INPUT[{li}] SKIPPED - program never produced output");
                            break;
                        }
                        }
                        TestContext.Out.WriteLine($"[gate5R] INPUT[{li}] -> {lines[li]}");
                        Type(lines[li]);
                    }
                }

                if (RunUntilAny(atRun, runMs, "N500:") < 0) { Type(""); RunUntilAny(atRun, 120_000, "N500:"); }
            }
            catch (System.Exception runEx)
            {
                TestContext.Out.WriteLine($"[gate5R] RUN threw: {runEx.GetType().Name}: {runEx.Message}");
                DumpSwapperGates("run threw");
                throw;
            }
            string runOut = ConsoleText().Substring(Math.Min(atRun, ConsoleText().Length));
            TestContext.Out.WriteLine("----- RUN console (this is cpu-stat's own output) -----");
            TestContext.Out.WriteLine(runOut);

            // PLACE-DOMAIN now succeeds (the domain's capability table at 0xB6000 matches the
            // microword lane byte for byte), so the failure has moved into RUN:
            //     *** FATAL SYSTEM ERROR ***  ND-500(0) error: The Swapper stopped
            //     NOT KNOWN TRAP  at program address:  0   1400000B
            // Until now nothing dumped state AFTER this step, so the CPU state and the message
            // sequence at the actual failure were invisible - every gate stopped one stage short
            // of it. Same mistake as arming a log at the wrong stage; dump where the event is.
            DumpSwapperGates("after run");
            DumpRealCpuTrace("after run");

            // THE WRITE TRAIL. Dumped BEFORE the assertion below, deliberately: the assert
            // is the goal check and it currently FAILS, so anything printed after it never
            // runs. That is exactly why the existing MpmTrace dump (in the other test) has
            // never produced output on this lane.
            TestContext.Out.WriteLine(
                $"----- MPM WRITES to both message blocks (0x00420D30 +512), recorded "
                + $"{_nd500if.MpmTrace.TotalRecorded}, ring {_nd500if.MpmTrace.Capacity} -----");
            TestContext.Out.WriteLine(_nd500if.MpmTrace.Dump());
            _nd500if.MpmTrace.Disable();
            // Flush the uncapped trail BEFORE the assertion - the assert currently fails, and
            // anything after it never runs.
            _bridge?.FlushMonLog();

            // WHOLE-RUN MICFU tally. NOT the staged EV ring, which holds ~52 messages and so
            // answers "what happened last", never "did this ever happen". MicfuHistogram()
            // already existed for exactly this - see its doc comment.
            if (_nd500if?.Servicer != null)
            {
                GateLine("[gates after run] MICFU TALLY (whole run): "
                    + _nd500if.Servicer.MicfuHistogram());

                // WHERE THE DMEMRDs POINT. The MICFU tally says HOW MANY (LINKER-B01: 173,141,
                // one per swapper announce) but a count cannot say whether the swapper is stuck
                // on a single pointer or walking and having its results discarded - and those
                // need different fixes. This prints the first three and the last three plus
                // whether the source address ever changed at all.
                GateLine("[gates after run] " + _nd500if.Servicer.DmemrdReport());
            }

            // WHOLE-RUN abort-guard tally, same discipline as the MICFU one above: a plain
            // per-instruction counter, never a ring. See ND5000UC DIAGNOSTICS.md.
            //
            // WHAT A ZERO PROVES, and it is the reason this line exists. An abort guard is a
            // CONDITIONAL EARLY RETURN - it can only change behaviour on a path where
            // InstructionAborted is already true at that point. So "none" is not "the guards
            // probably did not matter": it is proof that the guarded instructions behaved
            // IDENTICALLY with and without their guards for this run, which makes any behaviour
            // change in this run attributable to the other changes in flight. That is what settles
            // the cross-session attribution question without bisecting nine changes apart.
            //
            // A NON-ZERO Chain count is the more interesting outcome: it would mean a page fault
            // inside CHAIN's static-link walk was previously being reported as an ILLEGAL OPERAND
            // VALUE trap, because a faulted read returns 0 and 0 is CHAIN's documented
            // end-of-chain sentinel (ND-500 Reference Manual 15.7) - an emulator fault that reads
            // as a bug in the guest program.
            if (_realCpu != null)
            {
                GateLine("[gates after run] " + _realCpu.AbortGuardReport());

                // THE LAST TRAP, WITH THE CPU'S OWN REASON - including ones SINTRAN never saw.
                //
                // The MON trail only carries traps that STOP and get forwarded. A trap the
                // domain handles locally through its own ENTT/RETT vector never appears there
                // at all, so an entire class of failure was invisible: NC-A06 and CAT-CAT5-B06
                // both print "divide by zero" from their OWN runtime, meaning the ND-500 raised
                // it and the program caught it. Nothing in our logs named the instruction.
                //
                // IT IS A LAST VALUE, NOT A LIST. Read it only against a run whose terminal
                // event you already know - for CAT the divide-by-zero IS the last thing that
                // happens, so it is the right answer there. On a run that continues afterwards
                // this line describes something older, exactly like LastPageFault. The label
                // says LAST so nobody reads it as "the trap that ended the run".
                // PER-CONDITION, because the single LAST value is almost always a page fault.
                // MEASURED: hunting a divide-by-zero in CAT-CAT5-B06 and PLANC-500-G00, the
                // LAST TRAP line reported an MMU page fault in both - the DZ had fired earlier
                // and been overwritten. On a demand-paged machine the rare condition you want
                // is always the one that got clobbered.
                GateLine("[gates after run] " + _realCpu.TrapConditionReport());
                // WHERE DID IT SPIN? Only meaningful when the run made few or no monitor
                // calls; a healthy run spreads its samples thinly over the whole program.
                GateLine("[gates after run] " + PcSampleReport(12));
                // STOPS vs RESTARTS - the bridge has counted this all along and NOTHING
                // printed it. A MON call forwarded to SINTRAN that never gets a restart is
                // a parked process, and the difference between the two counters names how
                // many are outstanding without needing the trail at all.
                GateLine("[gates after run] " + (_bridge != null ? _bridge.MonPathReport() : "MON-PATH: no bridge"));

                // SAVE THE PACK AS THE MACHINE LEFT IT. [ND500_SAVE_PACK=<path>]
                //
                // The pack is mounted from a byte[] read out of the image file, and NOTHING
                // ever writes it back - MEASURED 2026-08-26: the ND-500 PLANC compiler accepted
                // an object file, reported "11 LINES COMPILED. 0 DIAGNOSTICS.", and the image on
                // disk was byte-identical afterwards with the object file still all zeroes. So
                // EVERYTHING A PROGRAM WRITES TO DISK IS INVISIBLE TO US, and "the file is
                // empty" cannot be told from "the file was never saved".
                //
                // That is not just a missing convenience - it silently caps what this lane can
                // demonstrate. A compile cannot be checked by looking at its output, and a
                // compile-then-link chain cannot exist at all, because run two starts from the
                // pristine image again.
                //
                // Reading it back through StorageManager.ReadBlock gets the LIVE volume, not
                // our copy of the input, so it shows what the guest actually wrote.
                {
                    string savePack = Environment.GetEnvironmentVariable("ND500_SAVE_PACK");
                    if (!string.IsNullOrWhiteSpace(savePack))
                    {
                        try
                        {
                            var (ctrl, unit) = _machine.ResolveBootDevice("BD0");
                            if (ctrl == null)
                            {
                                GateLine("[gates after run] SAVE-PACK: cannot resolve BD0");
                            }
                            else
                            {
                                long total = new FileInfo(_imagePath).Length;
                                const int chunk = 1 << 20;
                                using var outFile = File.Create(savePack);
                                for (long pos = 0; pos < total; pos += chunk)
                                {
                                    int want = (int)Math.Min(chunk, total - pos);
                                    byte[] block = _machine.StorageManager.ReadBlock(ctrl, unit, pos, want);
                                    outFile.Write(block, 0, block.Length);
                                }
                                GateLine($"[gates after run] SAVE-PACK: wrote {total} bytes to {savePack}");
                            }
                        }
                        catch (Exception saveEx)
                        {
                            // Never let a diagnostic kill the run it is diagnosing.
                            GateLine($"[gates after run] SAVE-PACK FAILED: {saveEx.GetType().Name}: {saveEx.Message}");
                        }
                    }
                }

                GateLine("[gates after run] LAST TRAP (may predate the end of the run): "
                    + _realCpu.LastTrapReason);

                // DID ANY ADDRESS TRANSLATE OFF OUR SHADOW INSTEAD OF SINTRAN'S TABLES?
                //
                // The MMU prefers the guest's real capability walk and falls back to the
                // emulator's PCBTable shadow when that walk has no starting point (PSTP or PS
                // zero). The shadow only covers segment 1, a running SINTRAN cannot edit it, and
                // outside segment 1 it is usually zero - so the fallback does not FAIL, it
                // returns a capability nobody wrote and the access lands somewhere plausible.
                //
                // ZERO IS THE INTERESTING VALUE HERE, and it is a real proof rather than an
                // absence of noise: it says every access outside segment 1 in this run was
                // translated through SINTRAN's own tables. A NON-ZERO count says some address
                // was resolved from a guess, and the per-segment lines in the log name which
                // segment and why the real walk could not start.
                //
                // This matters for more than the swapper. Measured across the vendor corpus,
                // three logical segments are in live use: 1 (twelve of thirteen DOMs), 2
                // (BM-FILERE-B02, whose PROG is Seg[2] at entry 0x1000A2DC) and 22 (LINKER-B01
                // at 0xB0013B41, and LINKAGE-LOAD-H02). Any program outside segment 1 depends
                // entirely on the real walk, so this line is the gate for running them at all.
                // REPORTED WITH ITS DENOMINATOR. The first version of this line printed only the
                // fallback count, and gate 5R duly reported "none" - which was true and told us
                // nothing, because CPU-STAT lives entirely in segment 1 and never gave the
                // instrument a chance to fire. SegmentTranslationReport() says NOTHING MEASURED
                // in that case instead of implying a pass.
                GateLine("[gates after run] SEGMENT TRANSLATION: " + _realCpu.SegmentTranslationReport());
            }

            DumpConsole("gate5R end");

            // THE CONSOLE TAIL GOES IN THE GATE FILE TOO, and it is the single most useful thing
            // in it when a run FAILS. DumpConsole writes to TestContext.Out, which is only visible
            // at a verbosity that kills this test host (see GateLine). So on the run that matters
            // most - the one that failed - the machine's own last words were unreadable.
            //
            // Measured need: pointing this lane at LINKAGE-LOAD-H02 (segment 22) gave MICFU 24B:4
            // against CPU-STAT's 218, i.e. it placed, started, and stopped after four MON
            // round-trips. The gate counters said THAT it stopped; only the console says WHY.
            //
            // Bounded to the tail: the full console is large, and the interesting part of a stop
            // is always the end.
            string tail = ConsoleText() ?? string.Empty;
            const int ConsoleTailChars = 1200;
            if (tail.Length > ConsoleTailChars) tail = tail.Substring(tail.Length - ConsoleTailChars);
            GateLine("[gates after run] CONSOLE TAIL (last " + ConsoleTailChars + " chars):");
            GateLine(tail.Replace("\r", ""));

            // The report line every other lane produces. Asserted on the LEAST
            // machine-specific field: the operating system string, which comes
            // from SINTRAN itself rather than from any CPU identity byte.
            string expect = Environment.GetEnvironmentVariable("ND500_EXPECT");
            if (string.IsNullOrWhiteSpace(expect)) expect = "Sintran III";
            Assert.That(runOut, Does.Contain(expect),
                "cpu-stat must print its report - every monitor call on this lane was "
                + "answered by REAL SINTRAN over the 5MPM mailbox, with no C# "
                + "SintranEmulation in the path");
        }

        [Test]
        public void Gate5_PlaceAndRunCpuStatDomain_UserProgramExecutes()
        {
            BootAndLogin();

            // ── DIAGNOSTIC: does SINTRAN ITSELF see the two files we put on
            // the pack? Asked at the @ prompt, BEFORE entering the ND-500
            // monitor, so a monitor-side "NO SUCH FILE NAME" can be told apart
            // from a plain file-system lookup failure. Costs two console lines.
            int atLs = ConsoleLength();
            // follow the same domain, or this probe reports on a file the run never places
            string lsDomain = Environment.GetEnvironmentVariable("ND500_DOMAIN");
            if (string.IsNullOrWhiteSpace(lsDomain)) lsDomain = "CPU-STAT";
            Type("list-files " + lsDomain + ":DOM,");
            AnswerOutputFile(atLs);
            atLs = ConsoleLength();
            Type("list-files SWAP-FILE:DATA,");
            AnswerOutputFile(atLs);
            TestContext.Out.WriteLine("----- @LIST-FILES diagnostic -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atLs, ConsoleText().Length)));

            // ── SINTRAN-SIDE PREPARATION, at "@" (2026-09-02) ─────────────────────────────
            // The same knobs Gate5R takes, so a domain that lives on a floppy or needs a file
            // can be driven on THIS lane too - the microword lane had no way to run the
            // linkage loader (DIRECTORY NOT ENTERED at PLACE-DOMAIN) while the functional
            // lane could, which made "compare the two CPUs" impossible. Ronny 2026-09-02:
            // measure with both and compare.
            //   ND500_FLOPPY_DIR=1 + ND500_FLOPPY_UNIT=n  -> ENTER-DIRECTORY,,FLOPPY-DISC-1,n
            //   ND500_SINTRAN_PRE="cmd|cmd|..."           -> each typed at "@", waits for "@"
            {
                string floppyDir = Environment.GetEnvironmentVariable("ND500_FLOPPY_DIR");
                if (!string.IsNullOrWhiteSpace(floppyDir))
                {
                    string floppyUnit = Environment.GetEnvironmentVariable("ND500_FLOPPY_UNIT");
                    if (string.IsNullOrWhiteSpace(floppyUnit)) floppyUnit = "0";
                    int atDir = ConsoleLength();
                    Type("ENTER-DIRECTORY,,FLOPPY-DISC-1," + floppyUnit);
                    RunUntilAny(atDir, 60_000, "@");
                    TestContext.Out.WriteLine("----- ENTER-DIRECTORY console -----");
                    TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atDir, ConsoleText().Length)));
                }
                string preCmds = Environment.GetEnvironmentVariable("ND500_SINTRAN_PRE");
                if (!string.IsNullOrWhiteSpace(preCmds))
                {
                    string[] pre = preCmds.Split(new char[] { (char)124 });
                    for (int pi = 0; pi < pre.Length; pi++)
                    {
                        string cmd = pre[pi].Trim();
                        if (cmd.Length == 0) continue;
                        int atOne = ConsoleLength();
                        TestContext.Out.WriteLine($"[gate5] SINTRAN-PRE[{pi}] -> {cmd}");
                        Type(cmd);
                        if (RunUntilAny(atOne, 60_000, "@") < 0)
                            TestContext.Out.WriteLine($"[gate5] SINTRAN-PRE[{pi}] no '@' within 60s");
                        TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atOne, ConsoleText().Length)));
                    }
                }
            }

            EnterMonitor();
            DumpEngineState("after @nd-500");

            // First ND-500 command performs the CS download AND the swapper
            // auto-load (measured, gate 2's note).
            int atStatus = ConsoleLength();
            Type("status");
            StepAssert(RunUntilAny(atStatus, 240_000, "N500:") >= 0, "status -> N500: (CS + swapper auto-load inside)");

            // ND500UC_LOADLOG_EARLY=1 arms the log BEFORE LOAD-SWAPPER (2026-08-24).
            //
            // It used to arm before START-SWAPPER, but that was still too late: the log's very
            // first line already read P=0x08008255, i.e. the swapper had run and parked at its
            // MON call ALREADY. So the first 3START happens during LOAD-SWAPPER, not
            // START-SWAPPER, and only a log opened here can contain it.
            //
            // The first 3START is the one that matters: the context block holds P=4 at that
            // point (measured at every stage), and the swapper nevertheless executes. HOW a
            // fetch at P=4 resolves - when the process's own capability table gives segment 0
            // a ZERO program capability - is the open question.
            if (Environment.GetEnvironmentVariable("ND500UC_LOADLOG_EARLY") == "1")
            {
                // A DISTINCT FILE. The PLACE-DOMAIN arming further down calls StartLoadLog on
                // the SAME ND500UC_LOADLOG path, which reopens and overwrites whatever this one
                // captured - measured, the "early" log came out byte-identical to the
                // place-domain log, same 3324512 start tick and same 35.7 MB, because it WAS
                // the place-domain log.
                string earlyLogPath = Environment.GetEnvironmentVariable("ND500UC_LOADLOG");
                earlyLogPath = string.IsNullOrEmpty(earlyLogPath)
                    ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nd500uc-early-loadlog.txt")
                    : earlyLogPath + "-early.txt";
                _adapter.Cpu.StartLoadLog(earlyLogPath);
                TestContext.Out.WriteLine($"[gate5] LOAD LOG armed EARLY (load-swapper) -> {earlyLogPath}");
            }

            int atLoad = ConsoleLength();
            Type("load-swapper SWAPPER");
            StepAssert(RunUntilAny(atLoad, 240_000, "N500:") >= 0, "LOAD-SWAPPER returned to N500:");

            // (the previous arming point, kept disabled) at START-SWAPPER, instead
            // of at PLACE-DOMAIN below.
            //
            // WHY (2026-08-24). P is written by exactly ONE microword pair - 010460
            // `AD,NPC PASSAA AA,DP1` then 010461 `AD,PC` - and PASSAA is a straight
            // pass-through, so the microcode composes NO segment: P is the context block's P
            // slot verbatim. Confirmed in the listing, in the engine's decode, and live:
            //     12337 P=08000C5C DP=00000004     <- before
            //     10460 P=08000C5C DP=08008611     <- the value arrives
            //     12340 P=08008611 DP=08008611     <- P is now that value
            // But all 16 pairs in the place-domain log are RESUMES, restoring a segment-1
            // address a previous save had already put there, so they cannot show how the FIRST
            // start gets its segment. Only a log that starts at START-SWAPPER can.

            int atStart = ConsoleLength();
            Type("start-swapper");
            StepAssert(RunUntilAny(atStart, 240_000, "N500:") >= 0, "START-SWAPPER returned to N500:");
            DumpEngineState("after start-swapper");
            long ticksAtStart = _adapter.Cpu.TickCount;

            // ── The PROCESS CONTEXT-BLOCK BASE, read out of the LIVE store.
            // Sub 007773 (`ALU,A+B A,XD,LARG B,AM#23 D,AM#23 POPRET`) adds a
            // long-argument constant to the context address, and that constant
            // is 0 in the FILE - ND-60.136.04A 8.10.6.4 says the loader always
            // patches words after the download, and the live machine is
            // recorded as running 007773 := 0x25000. Anything that reads a
            // context block with base 0 addresses the WRONG block, so print
            // what the SINTRAN-downloaded store actually holds rather than
            // assume the sync worked. LARG is the 32-bit overlay of word bits
            // 31-0 = the low half of Mid plus Arg.
            {
                const int Sub7773 = 0x0FFB;                 // 007773 octal
                uint larg = (uint)(((_adapter.Cpu.Cs.Mid[Sub7773] & 0xFFFF) << 16)
                                   | _adapter.Cpu.Cs.Arg[Sub7773]);
                TestContext.Out.WriteLine(
                    $"[gate5] context-block base (sub 007773 LARG) = 0x{larg:X8} " +
                    $"({Convert.ToString(larg, 8)}B) - the file has 0, the live machine 0x25000");
            }

            // ── GIVE-N500-PAGES: the step this test was MISSING (Ronny,
            // 2026-08-19). The documented bring-up sequence is
            //   MASTER-CLEAR / LOAD-CONTROL-STORE (SYSTEM)CONT-STORE-DATA /
            //   MICRO-START 0 / LOAD-SWAPPER (SYSTEM)SWAP / START-SWAPPER /
            //   GIVE-N500-PAGES 1000B
            // and the last line is not optional for running a user program:
            // shared memory starts ALL owned by the ND-100 and pages have to be
            // handed to the ND-500 for user code and data ("All system tables
            // are located in memory belonging to the ND-100" - the ND-500
            // monitor command reference in SINTRAN-Commands.md). Without it a
            // placed domain has no pages of its own to run in.
            // The first three commands are NOT issued here because this test
            // reaches the same state by a MEASURED route: the FIRST ND-500
            // command performs the control-store download and the swapper
            // auto-load inside itself (gate 2's note) - what the real machine
            // does by itself after a cold start.
            // Ask the machine what it thinks its memory map IS before asking
            // it to hand pages over - MEMORY-CONFIGURATION "lists the current
            // map (ND-500 addr 0 -> ND-100 page, register block, PST)", so a
            // refusal below can be read against the map rather than guessed at.
            int atMemConf = ConsoleLength();
            Type("memory-configuration");
            if (RunUntilAny(atMemConf, 120_000, "N500:") < 0)
            {
                Type("");
                RunUntilAny(atMemConf, 60_000, "N500:");
            }
            TestContext.Out.WriteLine("----- MEMORY-CONFIGURATION console -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atMemConf, ConsoleText().Length)));

            // MEASURED 2026-08-19: `give-n500-pages 1000B` (= 512 pages = 1 MB)
            // answers "ND-500(0) error: Memory not available" on this machine.
            // The pages are TAKEN FROM THE ND-100 ("The specified number of
            // pages are taken from the ND-100 and released to the ND-500" -
            // SINTRAN-Commands.md), and this ND100Machine has 2 MB in total, so
            // the ask may simply be bigger than the ND-100's free pool rather
            // than the memory map being wrong (MEMORY-CONFIGURATION above
            // prints the known-good live map). One boot, all the evidence: ask
            // for progressively fewer pages and record every answer, stopping
            // at the first size the monitor accepts.
            string[] pageAsks = { "1000B", "400B", "100B", "40B", "10B" };
            int giveDone = -1;
            var giveLog = new StringBuilder();
            bool giveAccepted = false;
            string acceptedPages = "none";
            for (int i = 0; i < pageAsks.Length && !giveAccepted; i++)
            {
                int atGive = ConsoleLength();
                Type("give-n500-pages " + pageAsks[i]);
                giveDone = RunUntilAny(atGive, 120_000, "N500:");
                if (giveDone < 0)
                {
                    Type("");
                    giveDone = RunUntilAny(atGive, 60_000, "N500:");
                }
                string one = ConsoleText().Substring(Math.Min(atGive, ConsoleText().Length));
                giveLog.Append(one);
                giveAccepted = giveDone >= 0 && !one.Contains("error") && !one.Contains("ERROR");
                if (giveAccepted)
                {
                    acceptedPages = pageAsks[i];
                }
            }
            TestContext.Out.WriteLine("----- GIVE-N500-PAGES console -----");
            TestContext.Out.WriteLine(giveLog.ToString());
            TestContext.Out.WriteLine($"[gate5] ND-500 pages accepted at: {acceptedPages}");

            // ── STEP 0: the ND-500 swap file ───────────────────────────────
            // MEASURED 2026-08-18: without this, PLACE-DOMAIN answers
            // "SWAPPING SPACE NOT AVAILABLE". An ND-500 process needs somewhere
            // to swap its segments, and a swap file is an INSTALLATION step, not
            // part of a SINTRAN distribution - neither this pack nor the
            // production pack sintran_m.img ships one.
            // (SYSTEM)SWAP-FILE:DATA is a 2000-page CONTIGUOUS file written onto
            // the work pack beforehand; DEFINE-SWAP-FILE requires exactly that:
            // "The file must be a contiguous file, and must be created before
            // this command is used ... user SYSTEM must have at least read and
            // write access (RW) to it" (SINTRAN-Commands.md, ND-500 Monitor
            // commands). The same entry notes the definition "will survive a
            // warm start, but not a cold start" - this test boots cold every
            // run, so the command belongs here in the test and NOT on the pack.
            // MEASURED 2026-08-18 (run 3): the bare name `SWAP-FILE` answered
            // "NO SUCH FILE NAME". Whether that is the name spelling or the
            // file's own metadata is not something one boot can tell apart, so
            // the spellings are tried in order and every answer is printed -
            // one boot, all the evidence. The loop stops at the first spelling
            // that produces no error line.
            string[] swapNames =
            {
                "SWAP-FILE:DATA",
                "SWAP-FILE",
                "(SYSTEM)SWAP-FILE:DATA",
            };
            int swapDone = -1;
            var swapLog = new StringBuilder();
            bool swapAccepted = false;
            for (int i = 0; i < swapNames.Length && !swapAccepted; i++)
            {
                int atSwap = ConsoleLength();
                Type("define-swap-file " + swapNames[i]);
                swapDone = RunUntilAny(atSwap, 120_000, "N500:");
                if (swapDone < 0)
                {
                    Type("");
                    swapDone = RunUntilAny(atSwap, 60_000, "N500:");
                }
                string one = ConsoleText().Substring(Math.Min(atSwap, ConsoleText().Length));
                swapLog.Append(one);
                // No error line at all = the monitor took it.
                swapAccepted = swapDone >= 0
                               && !one.Contains("NO SUCH FILE NAME")
                               && !one.Contains("NOT CONTIGUOUS")
                               && !one.Contains("ILLEGAL")
                               && !one.Contains("ERROR");
            }
            string swapText = swapLog.ToString();
            TestContext.Out.WriteLine("----- DEFINE-SWAP-FILE console -----");
            TestContext.Out.WriteLine(swapText);
            TestContext.Out.WriteLine($"[gate5] swap file accepted = {swapAccepted}");

            // ── SYSTEM PARAMETERS (2026-08-21, research item R4b).
            // MEASURED end to end: cpu-stat's MON 422B GSWSP is announced correctly,
            // SINTRAN processes it (SMCNO := 0o422), asks for a parameter-3 write-back
            // (inbound NUMPA = 0x0004), the MICFU 30B/31B block copies are dispatched
            // and complete, and the microcode's answer copy-back (CS 010306B) writes
            // 0x08000E04 - exactly the cell cpu-stat reads - with 0x00000000. Every
            // mechanism works, so SINTRAN's answer genuinely IS zero, which for GSWSP
            // most likely means "no scratch segment available".
            // See the ND500UC notes, MON422-RETURN-PATH-MEASURED-2026-08-20.md
            //
            // SET-SYSTEM-PARAMETERS is in the authoritative bring-up list
            // (ND-30.003.007: LOAD-SWAPPER, START-SWAPPER, GIVE-N500-PAGES,
            // DEFINE-SWAP-FILE, SET-SYSTEM-PARAMETERS, SET-ND-500-AVAILABLE) and our
            // boot is the only step that skips it. The command reference documents only
            // the FORM - "SET-SYSTEM-PARAMETERS <parameter name>,<value>", SYSTEM user
            // only - and names no parameters, so which one governs scratch segments is
            // UNKNOWN. This dumps LIST-SYSTEM-PARAMETERS to find out from the live
            // machine rather than guessing, which is the measurement R4b asked for.
            int atParams = ConsoleLength();
            Type("list-system-parameters");
            int paramsDone = RunUntilAny(atParams, 120_000, "N500:");
            if (paramsDone < 0)
            {
                Type("");
                paramsDone = RunUntilAny(atParams, 60_000, "N500:");
            }
            TestContext.Out.WriteLine("----- LIST-SYSTEM-PARAMETERS console -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(Math.Min(atParams, ConsoleText().Length)));

            // MEASURED 2026-08-21, the live parameter list on this pack:
            //   NO-OF-PHYSICAL-SEGMENTS    :  740B
            //   CLEAN-SEGMENT-N-PF         :  100B
            //   SWAPOUT-SEGMENT-N-PF       :  104B
            //   MAX-PAGES-FIXED            : 3507B
            //   DEFAULT-EXTRA-PAGES-TO-500 :    0B
            // Only FIVE parameters, and NONE of them names a scratch-segment pool -
            // so SET-SYSTEM-PARAMETERS is a weaker candidate for GSWSP's zero than R4b
            // assumed. The one sitting at zero is DEFAULT-EXTRA-PAGES-TO-500, which is
            // the only plausible lever here: GSWSP wants a stack-heap segment, and a
            // default of zero extra pages to the ND-500 is exactly the shape of
            // "nothing available to give you".
            //
            // TESTED 2026-08-21 AND THE THEORY IS DEAD. Sending
            // `set-system-parameters DEFAULT-EXTRA-PAGES-TO-500,40` at the N500: prompt
            // answers **NO SUCH COMMAND** on this SINTRAN, and the failed command also
            // desynced the console into the following PLACE-DOMAIN. Both
            // LIST-SYSTEM-PARAMETERS and SET-SYSTEM-PARAMETERS are documented as ND-500
            // monitor commands in SINTRAN-Commands.md, but only LIST exists in VSX/500 L
            // - the reference documents a command this version does not have, the same
            // way MON 441 PLACE is documented yet absent before M.
            // So SET-SYSTEM-PARAMETERS cannot be the missing bring-up step: it cannot be
            // issued at all. Do NOT re-add it - it only corrupts the command stream.
            //
            // What replaces it: the ND-500 monitor DOES have read-only segment commands.
            // If no scratch segment exists to hand out, GSWSP answering zero needs no
            // further explanation. These are read-only, so they cannot desync anything.
            // MEASURED 2026-08-21: `list-active-segments` puts up a sub-prompt
            // "Process number:" - it lists segments PER PROCESS, not a free pool. So it
            // has to run AFTER place-domain and be told which process. Process 1 is the
            // swapper and process 2 is the user program (the context trail pins that),
            // so both are asked. Answering the sub-prompt is a second Type() after the
            // prompt text appears - a bare CR just closes it and prints nothing.
            SegmentProbe("list-active-segments", "0");

            // Arm the capture only for the user-program conversation: the CS +
            // swapper delivery before this point is tens of thousands of strobes
            // and would swamp anything the user program does.
            var trace = new List<Nd3022TraceEntry>();
            _adapter.StrobeTrace = trace;

            // Arm the DATA WATCH over the swapper's frame area (2026-08-19).
            // The macro trail showed the swapper's RET at PSEG 0xF4C returning
            // to 0x08001431 - one byte BEFORE the IFKRET at 0x1432 - so a frame
            // cell holds a return address that is one byte low. The watch names
            // the instruction that wrote it. Range = the frames the trail
            // walked (B was 0x0802446C -> 0x08024420 -> 0x08024330).
            if (Environment.GetEnvironmentVariable("ND500UC_WATCH") == "1")
            {
                // Narrowed to the ONE frame the failing RET pops: PREVB at
                // 0x08024420 and RETA at 0x08024424. A wider range fills the
                // log with unrelated frame traffic long before the interesting
                // write happens.
                // ── The WHOLE process context block, not just its P slot.
                // ctx base = process * 400B + the 007773B LARG base (0x25000,
                // read out of the live store above), so process 2 = 0x25200,
                // and 011527B/011542B (`AM#23 := AM#22 << 10B`) address cells
                // within that 400B = 256-byte block.
                //
                // Why the whole block: the ND500 trap writer reads TWO
                // separate P values out of it -
                //   011274B/011275B  hw 12B-13B := ctx[224B]   trapping P
                //   011276B/011277B  hw 14B-15B := ctx[240B]   restart P
                // (NDInsight CARVE-ANSWER-ND500-TRAPWRITER-S2-CONTROL-2026-08-11).
                // 224B = 0x94 and 240B = 0xA0, i.e. 0x25294 and 0x252A0 - both
                // INSIDE the 256-byte block but PAST the 164B the context
                // save/load tables (010362B-010457B, 29 slots x 4) walk.
                // The question this run answers: does the engine ever write
                // those two cells at all? A watch pinned to the P slot alone
                // could never have shown it.
                _adapter.Cpu.WatchLow = 0x00025200;
                _adapter.Cpu.WatchHigh = 0x000252FF;
            }

            // ── The MON 422B GSWSP ANSWER CELLS (2026-08-20). cpu-stat's
            // startup routine calls
            //   0x080045BB  call MON 422B GSWSP, $0x8000DF8, $0x8000E00, $0x8000E04
            // where parameter 3 (0x08000E04) is the OUTPUT "logical segment
            // number actually assigned". The runtime then does
            //   0x0800462E  by1 := $0x8000E07          (its low byte)
            //   0x08004634  w1 putbf $0x8000E2C,$0x1B,$0x5   (into bits 31-27 = the SEGMENT field)
            //   0x08004654  b:= $0x8000E2C
            // so that returned segment number IS the top of the process's B.
            // Measured: the `w test $0x8000E04` at 0x0800463D finds ZERO, so B
            // comes out 0x00000004 and every frame lands in segment 0. This
            // watch answers whether anything ever writes the answer cell at
            // all, and which microword does it.
            if (Environment.GetEnvironmentVariable("ND500UC_WATCH_GSWSP") == "1")
            {
                _adapter.Cpu.WatchLow = 0x08000E00;
                _adapter.Cpu.WatchHigh = 0x08000E0F;
            }

            // ── FREEZE THE MACRO TRAIL AT A P (2026-09-02): ND500UC_TRAIL_FREEZE=<hex>.
            // The trail is a 256-entry ring; for a question about ONE instruction
            // far from the end of the run (the loader's 0xB001D663 store), the
            // run-up to that instruction is what is wanted, not the run's tail.
            {
                string tf = Environment.GetEnvironmentVariable("ND500UC_TRAIL_FREEZE");
                if (!string.IsNullOrWhiteSpace(tf)
                    && uint.TryParse(tf.Trim().Replace("0x", "").Replace("0X", ""),
                        System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint tfa))
                {
                    _adapter.Cpu.Prefetch.MacroTrailFreezeAt = tfa;
                    TestContext.Out.WriteLine($"[gate5] macro trail will freeze at P=0x{tfa:X8} (ND500UC_TRAIL_FREEZE)");
                }
            }

            // ── FREEZE THE MACRO TRAIL AT A VALUE (2026-09-07): ND500UC_TRAIL_FREEZE_W1=<hex>.
            // The value-anchored twin of the P freeze above. A wrong ADDRESS (e.g. the LINKER's
            // 0x3B45BD2 seg-0 data address at B0015B33) is a value you can see but a PC you would
            // have had to know in advance, and B0015B33 is mid-instruction so a P freeze cannot
            // even name it. Freezing when W1 reaches the value keeps the run-up to WHERE THE VALUE
            // APPEARED. See docs/TRACE-FACILITY-PLAN.md Piece 2.
            {
                string tfw = Environment.GetEnvironmentVariable("ND500UC_TRAIL_FREEZE_W1");
                if (!string.IsNullOrWhiteSpace(tfw)
                    && uint.TryParse(tfw.Trim().Replace("0x", "").Replace("0X", ""),
                        System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint tfwv))
                {
                    _adapter.Cpu.Prefetch.MacroTrailFreezeOnW1Enabled = true;
                    _adapter.Cpu.Prefetch.MacroTrailFreezeOnW1Value = tfwv;
                    TestContext.Out.WriteLine($"[gate5] macro trail will freeze when W1=0x{tfwv:X8} (ND500UC_TRAIL_FREEZE_W1)");
                }
            }

            // ── DEEP, P-WINDOWED MACRO TRAIL (2026-09-02): ND500UC_TRAIL_DEPTH=<n>
            // and ND500UC_TRAIL_WINDOW=lo-hi. The divergence hunt needs the
            // LOADER's own instruction stream (not the swapper's, which fills an
            // unwindowed 256-ring 240:16); a window over the loader segment plus a
            // deep ring keeps every loader instruction to the crash. The
            // functional lane has the symmetric ND500_ITRACE_DEPTH/WINDOW.
            {
                string td = Environment.GetEnvironmentVariable("ND500UC_TRAIL_DEPTH");
                if (!string.IsNullOrWhiteSpace(td) && int.TryParse(td.Trim(), out int d) && d > 0)
                {
                    _adapter.Cpu.Prefetch.SetMacroTrailDepth(d);
                    TestContext.Out.WriteLine($"[gate5] macro trail depth set to {d} (ND500UC_TRAIL_DEPTH)");
                }
                string tw = Environment.GetEnvironmentVariable("ND500UC_TRAIL_WINDOW");
                if (!string.IsNullOrWhiteSpace(tw))
                {
                    int dash = tw.IndexOf('-');
                    if (dash > 0
                        && uint.TryParse(tw.Substring(0, dash).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint lo)
                        && uint.TryParse(tw.Substring(dash + 1).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint hi))
                    {
                        _adapter.Cpu.Prefetch.MacroTrailWindowLow = lo;
                        _adapter.Cpu.Prefetch.MacroTrailWindowHigh = hi;
                        TestContext.Out.WriteLine($"[gate5] macro trail P-window armed on 0x{lo:X8}..0x{hi:X8} (ND500UC_TRAIL_WINDOW)");
                    }
                }

                // ── RE-PARSE LOG P-WINDOW (2026-09-02): ND500UC_REPARSE_WINDOW=lo-hi
                // pins the CALL re-parse log to one code region so the loader's
                // re-parse at 0xB001DD6F is not evicted by the swapper re-parses the
                // crash's trap handler triggers afterwards.
                string rw = Environment.GetEnvironmentVariable("ND500UC_REPARSE_WINDOW");
                if (!string.IsNullOrWhiteSpace(rw))
                {
                    int dash = rw.IndexOf('-');
                    if (dash > 0
                        && uint.TryParse(rw.Substring(0, dash).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint rlo)
                        && uint.TryParse(rw.Substring(dash + 1).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint rhi))
                    {
                        _adapter.Cpu.Prefetch.ReparseLogWindowLow = rlo;
                        _adapter.Cpu.Prefetch.ReparseLogWindowHigh = rhi;
                        TestContext.Out.WriteLine($"[gate5] re-parse log P-window armed on 0x{rlo:X8}..0x{rhi:X8} (ND500UC_REPARSE_WINDOW)");
                    }
                }
            }

            // ── ANY RANGE (2026-09-02): ND500UC_WATCH_RANGE=lo-hi, hex logical
            // addresses. The linkage loader on this lane RETurned to P=0 from a
            // frame at B=0xB0002820 - its return-address cell 0xB0002824 held
            // zero - and the only question is which instruction wrote it. The
            // data watch answers that (instruction, P, opcode, microword per
            // write); this knob points it without a code change per question.
            {
                string range = Environment.GetEnvironmentVariable("ND500UC_WATCH_RANGE");
                if (!string.IsNullOrWhiteSpace(range))
                {
                    int dash = range.IndexOf('-');
                    if (dash > 0
                        && uint.TryParse(range.Substring(0, dash).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint lo)
                        && uint.TryParse(range.Substring(dash + 1).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint hi))
                    {
                        _adapter.Cpu.WatchLow = lo;
                        _adapter.Cpu.WatchHigh = hi;
                        TestContext.Out.WriteLine($"[gate5] data watch armed on 0x{lo:X8}..0x{hi:X8} (ND500UC_WATCH_RANGE)");
                    }
                    else
                    {
                        TestContext.Out.WriteLine($"[gate5] ND500UC_WATCH_RANGE '{range}' not understood - expected lo-hi in hex; watch NOT armed");
                    }
                }
            }

            // ── THE ND-100 SIDE OF THE SAME QUESTION (2026-08-20, research item R1).
            // Everything above watches the ND-500. But the MON 422B GSWSP answer is
            // produced on the ND-100, inside the ND-500 System Monitor segment S3SM5
            // (load base 40000B), and we now know that segment HOLDS a worker for
            // monitor call 0422 at 0134066B - read out of a correct ND-100 disassembly
            // (the checked-in 030-S3SM5.asm is unusable: ND-500 mnemonics, 0-based file
            // offsets, half the file). See
            // the ND500UC notes, R1-R4-SETTLED-GSWSP-IS-IMPLEMENTED-2026-08-20.md
            //
            // Two candidates remain for the zero answer:
            //   (b) the hand-off never reaches the worker at all;
            //   (c) it reaches it and takes the error exit.
            // These addresses separate them in ONE boot:
            //   0125364B  the monitor-call dispatcher entry (LDD 64,X = the call number)
            //   0125401B  the table-A zero-slot JAZ (range 0..0350B)
            //   0125414B  the table-B rebase (SUB 0376B) - only high calls reach this
            //   0125417B  the table-B fetch, LDA ,X I -> [040437B + X]
            //   0134066B  the GSWSP worker ENTRY
            //   0134077B  its ERROR exit (SAA 2, behind the SAT 31 limit test)
            //   0134121B  its DISPATCH (JPL after building the block at X+7/+11/+13/+14)
            // Never entered -> (b). Entered then 0134077B -> (c), with the reason.
            if (Environment.GetEnvironmentVariable("ND500UC_WATCH_MON422") == "1")
            {
                // Addresses are written as OCTAL STRINGS on purpose: every address in the
                // ND-100 world is quoted in octal, and hand-converting them to hex is how
                // you get a watch that silently never fires. (Four of seven were wrong on
                // the first pass here.) Convert.ToUInt16(s, 8) makes the literal in the
                // code read identically to the address in the disassembly.
                // PASS 2 (2026-08-20). Pass 1 measured: dispatch-entry 125364B = 0 hits,
                // both table lookups = 0, but gswsp-entry 134066B = 2 and gswsp-dispatch
                // 134121B = 1, with NO hit on the error exit. So the worker runs and is
                // reached by some path OTHER than the 125364B dispatcher.
                //
                // Before building on that, rule out a spurious match: this watch compares
                // the 16-bit PC only, so the same value in another page table would count.
                // 134067B is the instruction immediately after the 1-word LDA at 134066B,
                // so if the stream really is aligned the way the disassembly reads,
                // hits(134067B) must be >= hits(134066B). If it is 0, the 134066B match is
                // an artifact and every conclusion from it is void.
                //   134066  044717  LDA  -49,B     entry
                //   134067  131003  JAZ  *3        -> 134072 when the argument is zero
                //   134070  044100  LDA  *64       the JAZ-NOT-taken arm
                //   134072  026102  LDD  66,X      the JAZ-taken arm
                //   134077  170402  SAA  2         ERROR exit
                //   134101  146115  RADD CLD SD DA the accept path
                //   134121  135054  JPL  I *44     dispatch
                CpuND100.DiagPcWatchReset();
                // PASS 3 (2026-08-21) - CORRECTS AN OVERSTATEMENT IN PASS 2.
                // Pass 2 reported "the worker does not take its error exit" from watching
                // 134077B alone. Disassembling past the dispatch shows the worker has
                // THREE error-2 exits, and 134077B is only the argument-check one. The
                // other two are the ALLOCATION failures, and they were never measured:
                //
                //   134130  LDX  -128,B        X := starting index
                //   134131  SAT  32            T := 32
                //   134135  SKP  DT GRE SX     while 63 >= X
                //   134137  LDA  ,X I -54,B    A := table[X]
                //   134140  JAZ  -> 134152     slot FREE -> take it
                //   134141  AAX  1             X++
                //   134143  SAA  2             ERROR 2 - table EXHAUSTED
                //   134150  SAA  2             ERROR 2 - that single slot BUSY
                //   134152  STX  -128,B        SUCCESS - store the found index
                //
                // This is a free-slot allocator over indices 32..63 (0o40..0o77), which
                // is a segment-number range. A SUCCESSFUL allocation therefore yields
                // 32..63 and NEVER 0 - so the zero we measure coming back to cpu-stat is
                // consistent with FAILURE, not with a successful allocation.
                // If 134143B or 134150B fires, "no scratch segment available" is
                // confirmed and the emulator is faithful.
                // PASS 4 (2026-08-21) - DOES THE REBASE RUN?
                // Pass 3 measured ALLOC-SUCCESS 134152B = 1 hit with X = 0o40, so the
                // allocator TAKES slot 32 and no error exit fires. Reading further shows:
                //
                //   134162  LDA -128,B      A := the allocated slot
                //   134163  AAA -32         A := A - 32        <-- 0-BASING REBASE
                //   134164  SAT 3
                //
                // The allocator table is 32..63, so this converts a slot index into a
                // 0-based segment number, and slot 0o40 = 32 gives 32 - 32 = ZERO.
                // If this runs, the zero cpu-stat receives is the CORRECT answer and
                // nothing is lost anywhere - which would kill the "lost in transit"
                // reading the same way ALLOC-SUCCESS killed "no segment available".
                //
                // The watch list holds 8 entries. ERR2-argcheck and ERR2-SLOT-BUSY are
                // dropped: both measured 0 in pass 3 and that question is settled.
                // ERR2-EXHAUSTED is kept as the one remaining failure sentinel.
                // 134163B is watched for A BEFORE the subtract and 134164B for A AFTER it
                // (the log records registers as the instruction is about to execute).
                // PASS 5 (2026-08-21) - WHERE DOES THE CAPABILITY WRITE LAND?
                //
                // Passes 2-4 are all SETTLED and their addresses are retired from the list:
                // the worker runs (134066B), allocates slot 0o40 (ALLOC-SUCCESS 134152B, no
                // error exit), and 134163B's `AAA -32` rebases it, so the ZERO cpu-stat
                // receives is the CORRECT answer. Do not re-measure those.
                //
                // What pass 5 asks. Reading 030-S3SM5 forward from the dispatch showed the
                // worker calls SGBUI ("segment build", 0o71630 = 0x7398 in the segment's own
                // symbol file), and SGBUI calls SETCA ("set capability", 0o63273 = 0x66BB).
                // SETCA does NOT store into the shared MPM window - it sets MICFU := 0o31
                // (via SETME 0o63007) and posts a BLOCK WRITE through the mailbox:
                //
                //   063310  SAA 31 ; JPL SETME      MICFU := 0o31 (physical segment WRITE)
                //   063324  LDA ,B 54               A := B[54]
                //   063325  LDT 23 ; SHT 1          T := 0o23 << 1 = 0o46
                //   063327  RMPY ST DA              A := A * 0o46          per-domain base
                //   063330  LDT ,B -75 ; SHT 1      T := segment * 2       the 2*seg index
                //   063332  RADD ST DD              add it in
                //   063334  STD ,X 7                MSG[7..10] := the 32-bit ND-500 address
                //   063335  JPL XTWAI               wait for the ND-500 to service it
                //
                // So the ND-500 target address is sitting in the A/D pair AT 063334B, and
                // the watch records A and D before the instruction executes. That is far
                // cheaper than decoding the microcode's descriptor at 011453B, and it does
                // not depend on attributing a whole-run ExecCount to the right stage.
                //
                // THE COMPARISON THIS FEEDS: the walk reads capability = MEM[AM#35 +
                // 2*segment] (012106B-012110B) with AM#35 from the two-level walk rooted at
                // DOMR = 0, i.e. ND-500 physical 0 - which the live MEM-CONF map puts at
                // ND-100 word 0x210000, the same cell task #64 measured (entry 0 zero,
                // entry 1 non-zero). If A/D here is not that address, SINTRAN's write and
                // the ND-500's read are looking at different places and we have the bug.
                //
                // WHICH SETCA CALL: SGBUI has two. 071754B passes a real fetched value;
                // 072004B passes A := 0 and is a ROLLBACK, reachable only after XTSWM or
                // the first SETCA has already failed. Static reading says only 071754B can
                // run (SGBUI took its success return, which needs 071760B MIN ,B -74, which
                // is reachable only through 071754B). Both are watched anyway - a static
                // proof is worth exactly one confirming measurement.
                //
                // ALIGNMENT SANITY, same trap as pass 2: this matches the 16-bit PC only,
                // so 063335B is watched as the neighbour of 063334B. If hits(063335B) is
                // not >= hits(063334B), the stream is not aligned the way the disassembly
                // reads and every number below is void.
                //
                // ══ RESULT: PASS 5 RAN AND IS VOID. DO NOT TRUST THESE NUMBERS. ══════════
                // Measured 2026-08-21: SETCA-ADDR-AD 063334B = 64 hits but its neighbour
                // 063335B = 2. The guard above says that alone voids it. Two further
                // independent confirmations that these are NOT SETCA executions:
                //   - ORDERING: the 063334B hits arrive BEFORE the 063273B entry hits. You
                //     cannot reach the middle of a routine before its entry.
                //   - REGISTERS: 063334B is `STD ,X 7`, so X must be the message base. The
                //     recorded hits have X = 0, 1, 2. Nonsense for a base address.
                // SGBUI-setca-ROLLBACK 072004B reported 121 hits, all PIL=14 with identical
                // D/T/X/B - one unrelated level-14 routine sitting at the same 16-bit PC.
                //
                // WHY IT CANNOT WORK, and this generalises: DiagPcWatch matches the 16-bit
                // PC ONLY. S3SM5 is a SWAPPABLE segment executing in the shadow ND-100
                // program's context, while resident SINTRAN code on levels 1 and 14 occupies
                // those same 16-bit addresses. A bare PC watch cannot identify code in a
                // swappable segment - PIL and B are not enough of a discriminator either,
                // since the collisions share them.
                //
                // ALSO: that run ended in "ND-500(0) timeout / *** FATAL SYSTEM ERROR ***",
                // NOT the usual PROTECT VIOLATION, so it is not even the reference
                // execution the rest of the analysis is built on.
                //
                // THE RIGHT PLACE TO MEASURE IS THE ND-500 SIDE: the MICFU 31B body at
                // 011453B, where addresses are MICROWORD addresses and cannot alias. Log
                // message words 0o7/0o10 (the 32-bit ND-500 target) at each dispatch. That
                // was the original plan; it was passed over as "more expensive" and the
                // shortcut cost two boots.
                // ════════════════════════════════════════════════════════════════════════
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("071754", 8), "SGBUI-setca-REAL");
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("072004", 8), "SGBUI-setca-ROLLBACK");
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("063273", 8), "SETCA-entry");
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("063310", 8), "SETCA-micfu31");
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("063334", 8), "SETCA-ADDR-AD");
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("063335", 8), "SETCA-addr-neighbour");
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("063337", 8), "SETCA-SUCCESS");
                CpuND100.DiagPcWatchAdd(Convert.ToUInt16("063341", 8), "SETCA-ERROR");

                // ── THE MPM WINDOW ITSELF (2026-08-20). The strobe trace above only
                // sees DMA the MICROCODE initiates (TAG 6/7). The message lives in the
                // MPM shared window, which the ND-100 reaches as ORDINARY MEMORY, so a
                // SINTRAN write there does not appear in the strobe trace at all. That is
                // why "no DmaWrite to 5AP3" was never evidence that SINTRAN wrote nothing.
                //
                // MpmAccessTrace is hooked at TracingRam.Read/Write - the single backing
                // store choke point - so it sees BOTH ports.
                //
                // DO NOT TRUST ITS THREAD ID FOR SOURCE ATTRIBUTION IN THIS HARNESS.
                // MpmAccessTrace's own header says the per-entry thread id separates
                // ND-100 from ND-500 "because the two CPUs run on different threads".
                // That is true of the app configuration and FALSE here: the microword
                // engine is stepped from MicrowordMicroStart on the ND-100 thread (see
                // the measured note at NDBusND500IF.cs, "must NOT kill the ND-100
                // thread ... it propagated into the SINTRAN run loop"), and the adapter
                // spins no thread of its own. Measured 2026-08-20: all 68 accesses to
                // this window report the SAME thread id, which therefore says nothing
                // about who made them. Read this trace by CONTENT and ordering only.
                //
                // Window = the three MON-call parameter VALUE slots. Message base is
                // ND-100 word 0x210718 (= byte 0x420E30, which is exactly the MESSBUFF
                // address MpmAccessTrace's own header cites - an independent confirmation
                // of the base). Parameters sit at word base+0o100 + 2(n-1):
                //   5AP1 word 0x210758 -> byte 0x420EB0
                //   5AP2 word 0x21075A -> byte 0x420EB4
                //   5AP3 word 0x21075C -> byte 0x420EB8   <- GSWSP's answer slot
                // 12 bytes covers all three.
                //
                // THE FORK THIS SETTLES: if nothing ever writes 0x420EB8 -> SINTRAN never
                // returns a value and the emulator is faithful. If something does ->
                // it is written late or read too early, and we have a bug to fix.
                // PASS 2 (2026-08-21): WIDENED TO THE WHOLE MESSAGE BLOCK.
                // Pass 1 watched only the three parameter value slots and showed that
                // nothing ever writes a value into 5AP3. But the strobe trace then showed
                // the inbound NUMPA reads back as 0x0004 - bit 2, the write-back mask for
                // parameter 3, which is exactly GSWSP's output parameter - and the
                // microcode duly reads 5AP3 right after (traces 3473->3483, 3506->3516).
                //
                // So SINTRAN DOES request the write-back and the microcode DOES honour
                // it. The value slot is simply empty. That means SINTRAN believes it put
                // a value somewhere, and we are looking in the wrong place - the same
                // class of defect as the R4 unit mismatch closed earlier.
                //
                // This window covers the ENTIRE message block (base byte 0x420E30, 256
                // bytes) so the answer can be found wherever it actually lands. Writes
                // only: reads are far more frequent and would flush the ring.
                _nd500if.MpmTrace.SetCapacity(8192);
                _nd500if.MpmTrace.Label = "whole-message";
                _nd500if.MpmTrace.CaptureReads = false;
                // WIDENED 2026-08-25 from (0x00420E30, 256) to cover BOTH message blocks.
                // The old window held only the requester block, and the swapper-side fields
                // are NOT in it: SWPFU=0o101, SWPST=0o103, HSWPI=0o104, SWPIN=0o105 all live
                // in SWMSG at 0x00420D30, and 5ACTSWAPPER writes them as `X:=SWMSG; *AAX
                // SWPST; STATX` (MP-P2-N500.NPL:145054) - the SWAPPER message, not the
                // requester's. So "no SWPST write was recorded" on the old window would have
                // been a SCOPE-LIMITED ZERO that says nothing about the machine, which is the
                // exact error shape that has cost this investigation two wrong answers today.
                // The two blocks are exactly 0x100 apart and contiguous, so one 512-byte
                // window spans SWMSG (0xD30..0xE2F) and the requester (0xE30..0xF2F) with
                // nothing clipped - SWPIN=0o105 is byte 138, well inside 256.
                _nd500if.MpmTrace.EnableWindow(0x00420D30, 512);
            }

            // ── Record cpu-stat's OWN instructions from its first one. The
            // macro trail is a 256-deep ring, so it can only show the tail;
            // the question here is what the startup routine at 0x0800453A
            // does, and in particular whether it reaches its MON 422B GSWSP
            // at 0x080045BB - the call the ND-PASCAL runtime uses to obtain
            // its stack-heap segment. Process 2 is the user program (process 1
            // is the swapper); the context trail pins that.
            _adapter.Cpu.Prefetch.UserTrailProcess = 2;

            // ── STEP 1: PLACE ──────────────────────────────────────────────
            // PLACE-DOMAIN <domain name> - "an executable ND-500 domain is made
            // ready for execution" (SINTRAN-Commands.md, ND-500 Monitor
            // commands). If the monitor wants more parameters it puts up its own
            // sub-prompt instead of returning to N500:, so a bare CR is sent to
            // close any sub-prompt before the wait is given up on.
            // ── THE UNCAPPED LOAD LOG (2026-08-23, at Ronny's direction) ─────
            // "log carefully what the microcode CPU is doing when a program is
            // loaded into a segment from ND-500-MON - every detail - so we can
            // replay that for the macro-level CPU."
            //
            // Armed for exactly the PLACE-DOMAIN window and NOT capped: every
            // microword and every memory access, with logical address, physical
            // address, width and VALUE. That is what makes the capability write
            // into segment 31's slot findable - the value is recorded beside the
            // address, so the writer names itself instead of being deduced.
            //
            // Goes to a FILE, not TestContext.Out: NUnit buffers test output until
            // the test finishes and a crash mid-boot has destroyed a run's evidence
            // before.
            //
            // Only when ND500UC_LOADLOG names a file: the log is not limited, and CPU-STAT alone, the smallest
            // program, writes 480 MB.
            string loadLogPath = Environment.GetEnvironmentVariable("ND500UC_LOADLOG");
            bool writeLoadLog = !string.IsNullOrEmpty(loadLogPath);
            if (writeLoadLog)
            {
                _adapter.Cpu.StartLoadLog(loadLogPath);
                TestContext.Out.WriteLine($"[gate5] LOAD LOG armed (uncapped) -> {loadLogPath}");
            }

            int atPlace = ConsoleLength();
            // SAME DOMAIN KNOB AS THE Gate5R LANE [ND500_DOMAIN], added 2026-08-26.
            // This test hardcoded CPU-STAT while Gate5R read ND500_DOMAIN, so the two lanes
            // could never be pointed at the SAME program - and comparing them is the whole
            // reason both exist. The attach comment says it plainly: everything on the ND-100
            // side stays real and ONLY the ND-500 CPU changes, so "works on one lane, fails on
            // the other" isolates the fault to the CPU rather than the interface, the swapper,
            // the domain load or the MON path. MEASURED the hard way: a run meant to put NC-A06
            // on the microword engine silently placed CPU-STAT instead and answered a question
            // nobody asked. Defaults to CPU-STAT so every existing invocation is unchanged.
            string ucDomain = Environment.GetEnvironmentVariable("ND500_DOMAIN");
            if (string.IsNullOrWhiteSpace(ucDomain)) ucDomain = "CPU-STAT";
            TestContext.Out.WriteLine($"[gate5] DOMAIN = {ucDomain} (ND500_DOMAIN, default CPU-STAT)");

            // ── OPERATOR COMMANDS AT "N500:" BEFORE PLACE-DOMAIN (2026-09-02) ─────────────
            // ND500_OPEN_FILE="cmd;cmd;..." - the Gate5R knob (OPEN-FILE ...,100,wx and the
            // like: a file-as-segment connect has to be made inside the monitor, at "@" it
            // answers NO SUCH FILE NAME). Same reason as the SINTRAN-PRE block above.
            {
                string openFileSpec = Environment.GetEnvironmentVariable("ND500_OPEN_FILE");
                if (!string.IsNullOrWhiteSpace(openFileSpec))
                {
                    string[] monitorCommands = openFileSpec.Split(';');
                    for (int c = 0; c < monitorCommands.Length; c++)
                    {
                        string one = monitorCommands[c].Trim();
                        if (one.Length == 0) continue;
                        int atOpen = ConsoleLength();
                        Type(one);
                        if (RunUntilAny(atOpen, 60_000, "N500:") < 0) { Type(""); RunUntilAny(atOpen, 60_000, "N500:"); }
                        // In the gate file too: a run that is ended from outside leaves nothing else behind.
                        GateLine("----- monitor command: " + one + " -----");
                        GateLine(ConsoleText().Substring(Math.Min(atOpen, ConsoleText().Length)));
                    }
                }
            }

            Type("place-domain " + ucDomain);
            int placeDone = RunUntilAny(atPlace, 240_000, "N500:");
            if (placeDone < 0)
            {
                TestContext.Out.WriteLine("[gate5] PLACE-DOMAIN did not return to N500: - sending a bare CR to close any sub-prompt");
                Type("");
                placeDone = RunUntilAny(atPlace, 120_000, "N500:");
            }
            if (writeLoadLog)
            {
                _adapter.Cpu.StopLoadLog();
                TestContext.Out.WriteLine(
                    $"[gate5] LOAD LOG closed: {_adapter.Cpu.LoadLogLines} lines -> {loadLogPath}");
            }

            // A SECOND uncapped log across RUN. The THA trap-vector decision
            // (011625B "is the handler zero") fires while the program EXECUTES, not
            // while it is placed, so the place-domain window cannot show it. Same
            // format, separate file, so the two windows can be read independently.
            string runLogPath = !writeLoadLog ? string.Empty
                : loadLogPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                ? loadLogPath.Substring(0, loadLogPath.Length - 4) + "-run.txt"
                : loadLogPath + "-run.txt";

            string placeText = ConsoleText().Substring(Math.Min(atPlace, ConsoleText().Length));
            TestContext.Out.WriteLine("----- PLACE-DOMAIN CPU-STAT console -----");
            TestContext.Out.WriteLine(placeText);
            DumpEngineState("after place-domain");

            // ── SEGMENTS AS THE PLACED DOMAIN SEES THEM (2026-08-21).
            // The question this answers: GSWSP hands back a scratch-segment number and
            // our measured answer is ZERO. If the placed process simply has no segment
            // to be given, zero is the correct answer and the emulator is faithful.
            // Process 1 is the swapper, process 2 the user program (the context trail
            // pins the numbering); 0 is asked too since the monitor may treat it as
            // "current". Read-only, so this cannot desync the command stream.
            if (Environment.GetEnvironmentVariable("ND500UC_WATCH_MON422") == "1")
            {
                SegmentProbe("list-active-segments", "2");
                SegmentProbe("list-active-segments", "1");
            }
            TestContext.Out.WriteLine(
                $"[gate5] place strobes so far = {trace.Count}, engine ticks since start-swapper = " +
                $"{_adapter.Cpu.TickCount - ticksAtStart}");

            // ── STEP 2: RUN ────────────────────────────────────────────────
            // RUN starts execution of the placed domain at its entry point
            // (domain header entry = 0x08000004, from our own disassembly of
            // cpu-stat.dom). The program prints its ~12 lines and calls
            // StopProgram, so the monitor comes back to N500: on its own.
            if (writeLoadLog)
            {
                _adapter.Cpu.StartLoadLog(runLogPath);
                TestContext.Out.WriteLine($"[gate5] RUN LOG armed (uncapped) -> {runLogPath}");
            }

            int atRun = ConsoleLength();
            Type("run");

            // ── A SESSION WITH THE RUNNING PROGRAM (2026-09-02) ───────────────────────────
            // ND500_INPUT="line|line|..." + ND500_PROMPT="Nll:" - each line is sent only after
            // the program has printed its prompt since the previous send, so nothing is typed
            // into a program that has not asked (the D4 lesson: an answer aimed at one question
            // landing in another). Withheld, and said so, if the prompt never comes. The
            // functional lane's RunDomainUnderRealSintran drives the linkage loader's
            // SET-DOMAIN / LOAD-SEGMENT / EXIT this way; this is the microword twin of it.
            {
                string domInput = Environment.GetEnvironmentVariable("ND500_INPUT");
                string promptText = Environment.GetEnvironmentVariable("ND500_PROMPT");
                if (!string.IsNullOrWhiteSpace(domInput) && !string.IsNullOrWhiteSpace(promptText))
                {
                    string[] lines = domInput.Split(new char[] { (char)124 });
                    int atWait = atRun;
                    for (int li = 0; li < lines.Length; li++)
                    {
                        int hit = RunUntilAny(atWait, 300_000, promptText, "N500:");
                        if (hit != 0)
                        {
                            TestContext.Out.WriteLine(hit < 0
                                ? $"[gate5] INPUT[{li}] WITHHELD - prompt '{promptText}' never appeared"
                                : $"[gate5] INPUT[{li}] WITHHELD - the program returned to N500: first");
                            break;
                        }
                        TestContext.Out.WriteLine($"[gate5] prompt '{promptText}' seen; INPUT[{li}] -> {lines[li]}");
                        atWait = ConsoleLength();
                        Type(lines[li]);
                    }
                }
            }

            int runDone = RunUntilAny(atRun, 300_000, "N500:");
            if (runDone < 0)
            {
                TestContext.Out.WriteLine("[gate5] RUN did not return to N500: - sending a bare CR to close any sub-prompt");
                Type("");
                runDone = RunUntilAny(atRun, 120_000, "N500:");
            }
            // Settle so any trailing output / stop record lands before capture.
            RunFor(5_000);

            if (writeLoadLog)
            {
                _adapter.Cpu.StopLoadLog();
                TestContext.Out.WriteLine(
                    $"[gate5] RUN LOG closed: {_adapter.Cpu.LoadLogLines} lines -> {runLogPath}");
            }
            string runText = ConsoleText().Substring(Math.Min(atRun, ConsoleText().Length));
            TestContext.Out.WriteLine("----- RUN console -----");
            TestContext.Out.WriteLine(runText);
            DumpEngineState("after run");

            _adapter.StrobeTrace = null;

            // ── ND-100 PC HIT REPORT (research item R1). Reads out the counters armed
            // before PLACE. A zero on "gswsp-entry" means the hand-off never reached the
            // worker (candidate b); a non-zero entry followed by "gswsp-ERROR-2" means it
            // ran and rejected the request (candidate c), and the logged registers carry
            // the argument it rejected.
            if (Environment.GetEnvironmentVariable("ND500UC_WATCH_MON422") == "1")
            {
                TestContext.Out.WriteLine("----- ND-100 PC hit counts (MON 422B GSWSP path) -----");
                for (int i = 0; i < CpuND100.DiagPcWatchCount; i++)
                {
                    TestContext.Out.WriteLine(
                        $"  {CpuND100.DiagPcWatchName[i],-16} @{Convert.ToString(CpuND100.DiagPcWatchList[i], 8),8}o " +
                        $"hits = {CpuND100.DiagPcWatchHits[i]}");
                }
                TestContext.Out.WriteLine($"----- first {CpuND100.DiagPcWatchLog.Count} hits with registers -----");
                for (int i = 0; i < CpuND100.DiagPcWatchLog.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + CpuND100.DiagPcWatchLog[i]);
                }

                // The MPM window itself - EVERY access to the three parameter value
                // slots, from BOTH ports. This is the one that separates "SINTRAN never
                // writes an answer" from "it writes one we never see".
                TestContext.Out.WriteLine(
                    $"----- MPM accesses to 5AP1/2/3 (0x420EB0..0x420EBB), " +
                    $"recorded {_nd500if.MpmTrace.TotalRecorded}, ring {_nd500if.MpmTrace.Capacity} -----");
                TestContext.Out.WriteLine(_nd500if.MpmTrace.Dump());
                _nd500if.MpmTrace.Disable();
            }

            // ── THE MON-CALL ARGUMENT WINDOW OF THE MESSAGE, as it actually
            // crossed the dataway. A MON call ships its arguments as
            // (address, value) pairs and the answer comes back the same way,
            // but the copy-back for MON 422B GSWSP stores ZERO into
            // 0x08000E04 - the cell whose returned segment number becomes the
            // top of the process's B. The question this answers is whether
            // SINTRAN ever WRITES a new value into the message's value slot,
            // or whether the read-back only ever sees what we sent. Every DMA
            // word in the argument window is printed with its ND-100 word
            // address and direction, in order.
            if (Environment.GetEnvironmentVariable("ND500UC_WATCH_GSWSP") == "1" && trace.Count != 0)
            {
                TestContext.Out.WriteLine("----- message argument window (DMA words 0x210730-0x210770) -----");
                int shown = 0;
                for (int i = 0; i < trace.Count && shown < 4000; i++)
                {
                    Nd3022TraceEntry e = trace[i];
                    if (e.Op != Nd3022Op.DmaRead && e.Op != Nd3022Op.DmaWrite)
                    {
                        continue;
                    }
                    // Widened to the MESSAGE BASE (AM#12 = 0x0021071A) so the
                    // header fields are visible, not just the argument pairs:
                    // STOPR = base+11B = 0x210723, NUMPA = base+12B = 0x210724,
                    // MCNO = base+13B = 0x210725. Measured: SINTRAN answers
                    // MON 143B RSIO (it writes 1s into the value slots) but
                    // writes NOTHING for MON 422B GSWSP and flags no error, so
                    // the announce itself is the suspect - the MON number is
                    // the low halfword of the CALLG target (0xF8000112 -> 0x112
                    // = 422B; RSIO's 0xF8000063 -> 0x63 = 143B).
                    // TWO NARROW BANDS, not one wide one. A wide window filled
                    // the display cap at trace index 2721 - before the RSIO and
                    // GSWSP announces - and an empty result from a truncated
                    // window is evidence about the FILTER, not about the
                    // machine. Band 1 is the announce triple written by
                    // 010533B-010535B (STOPR=base+9=0x210721, NUMPA=base+10,
                    // MCNO=base+11; base=0x210718 because AM#12=0x21071A is
                    // base+2 and 010531B positions the writer at AM#12+5).
                    // Band 2 is GSWSP's answer slot (5AP3).
                    bool announceWord = e.Address >= 0x210721 && e.Address <= 0x210723;
                    bool answerWord = e.Address >= 0x21075C && e.Address <= 0x21075D;
                    if (!announceWord && !answerWord)
                    {
                        continue;
                    }
                    TestContext.Out.WriteLine(
                        $"  [{i}] {e.Op} addr=0x{e.Address:X6} val=0x{e.Value:X4} tag={Convert.ToString(e.Tag, 8)}B");
                    shown++;
                }
            }

            if (_adapter.Cpu.Prefetch.UserTrail.Count != 0)
            {
                TestContext.Out.WriteLine(
                    $"----- cpu-stat's own instructions (first {_adapter.Cpu.Prefetch.UserTrail.Count}) -----");
                for (int i = 0; i < _adapter.Cpu.Prefetch.UserTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.Prefetch.UserTrail[i]);
                }
            }

            // The instruction recorder of the engine, on with ND500UC_ITRACE_WINDOW=lo-hi (hex).
            if (_adapter.Cpu.ITraceCount != 0)
            {
                System.Collections.Generic.IReadOnlyList<string> rows = _adapter.Cpu.ITrace;
                TestContext.Out.WriteLine($"----- instruction trace: last {rows.Count} of {_adapter.Cpu.ITraceCount} -----");
                for (int i = 0; i < rows.Count; i++)
                {
                    TestContext.Out.WriteLine("  IT " + rows[i]);
                }
            }

            if (_adapter.Cpu.Prefetch.ReparseLog.Count != 0)
            {
                TestContext.Out.WriteLine("----- CALL re-parse entries -----");
                for (int i = 0; i < _adapter.Cpu.Prefetch.ReparseLog.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.Prefetch.ReparseLog[i]);
                }
            }

            if (_adapter.Cpu.PChanges.Count != 0)
            {
                TestContext.Out.WriteLine("----- P changes (last 64) -----");
                for (int i = 0; i < _adapter.Cpu.PChanges.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.PChanges[i]);
                }
            }

            // ── EXECUTION COUNTS for the fault-classification words. The
            // diagnostic RINGS only hold bounded windows, so grepping them for
            // one of these addresses and finding nothing proves nothing at all.
            // ExecCount is kept for every microword over the WHOLE run, so it
            // can actually answer "did this ever execute".
            //
            // What each address is for:
            //   012207B  the I-side TSB walk entry
            //   012260B/012261B  the NO-PHYSICAL-PAGE test: the page-table entry
            //            just read (DATA) masked with 37777B; zero means no page
            //            and 012261B jumps to the page-fault arms
            //   012406B-012412B  AM#27 |= 100/101/102/104/105, the page-fault
            //            classification arms -> 012423B
            //   012431B  AL#24 := 46B, the PAGE FAULT trap number itself
            //   012413B/012414B  AM#27 |= 113/117 -> 011211B, the collector
            //   011140B-011145B  the outer classification arms (6/7/10/106/107/110)
            //   011211B  the collector that escalates to the swapper
            //   012337B  P := AM#36, the mid-instruction anchor restore
            // If 012431B never runs, no page fault is ever reported - which is
            // what the trap record (TRAPN = 0) and SINTRAN (only ever trap 33)
            // already suggest.
            string[] faultWords = new string[]
            {
                "12207", "12260", "12261", "12266", "12276", "12300",
                "12406", "12407", "12410", "12411", "12412", "12413", "12414",
                "12423", "12431",
                "11140", "11141", "11142", "11143", "11144", "11145",
                "11211", "11154", "12337", "11370", "11243", "11244",
                // ── The REGISTER-SEEDING path (2026-08-20). cpu-stat stores
                // into its own frame at its third instruction without ever
                // executing an ENTD, so its B can only come from the context
                // block, and the block is seeded by SINTRAN over the mailbox
                // BEFORE the 23B START:
                //   011561B  MICFU 21B 3WREG - the register-BLOCK write entry
                //   011570B  its per-register loop step
                //   011533B  MICFU 17B 3DEPR - the single register DEPOSIT
                //   011542B  the shared address setup (ctx base + reg*4)
                //   011544B  the actual 32-bit store into the context block
                //   010425B  the context LOAD slot that drives B
                //   010344B  the per-slot read of the context load loop
                // A zero count on 011544B means nothing ever seeded the block.
                "11561", "11570", "11533", "11542", "11544", "10425", "10344",
                // ── The MONITOR-CALL ANNOUNCE writer and the argument walk
                // (2026-08-20).
                //
                // STALE CLAIM REMOVED 2026-08-21. This comment used to say
                // "cpu-stat's message gets exactly ONE MOCALL announce for the
                // whole run - STOPR=1, NUMPA=0, MCNO=9 (MON 11B TIME)" and blamed
                // the announce writer. That was a TRUNCATION ARTIFACT: the dump
                // hit its display cap before the later announces. All four calls
                // announce correctly - MCNO 0x0009, 0x004C, 0x0063 and 0x0112 -
                // and GSWSP's announce carries STOPR=1 with NUMPA=3, not 0.
                // SINTRAN processes it (SMCNO := 0x0112) and asks for a parameter-3
                // write-back (inbound NUMPA = 0x0004). The announce is NOT the
                // defect. See
                // the ND500UC notes, MON422-RETURN-PATH-MEASURED-2026-08-20.md
                //   010503B/010504B  the MOCALL entry (AD,PC B,AM#36 D,DP, PRF,START)
                //   010530B-010536B  the stop-record writer: 010531B positions
                //                    AL#20 at the message, 010532B ships P,
                //                    010533B-010535B the rest of the record
                //   010514B/010522B  the argument walk (loop / last-argument)
                //   010302B/010303B/010306B  the answer copy-back
                // If the announce writer's count is 1 while the argument walk
                // ran for every call, the announce is the defect.
                "10503", "10504", "10530", "10531", "10532", "10533", "10534",
                "10535", "10536", "10514", "10522", "10302", "10303", "10306",
                // ── THE MICFU DISPATCH AND THE BULK BLOCK COPIES (2026-08-21).
                // Measured: right after answering GSWSP, SINTRAN builds a NEW
                // message with MICFU = 0o30 - the ND-500-memory-to-ND-100 block
                // copy. Handing back a scratch segment means actually setting the
                // segment up, which is bulk work, so cpu-stat's parameter
                // write-back may only happen once that work order completes.
                // These counts answer whether our engine ever SERVICES it:
                //   007635B  the MICFU dispatch (AM#22 := AM#22+1 ; JMPREL)
                //   007666B  the table slot for MICFU 30B -> JMP 11433
                //   007667B  the table slot for MICFU 31B -> JMP 11453
                //   011433B  MICFU 30B body, ND-500 -> ND-100
                //   011447B/011450B/011451B  its copy loop (read 32 bits, ship, repeat)
                //   011453B  MICFU 31B body, ND-100 -> ND-500
                //   011467B/011470B/011471B  its copy loop (16 bits per step)
                //   012026B  the software page walk the copies use with paging OFF
                //   007604B/007606B  HL:=LL, then ALU,FZRO D,DPROCC = paging OFF
                // A zero on 011433B means the work order is never serviced at all,
                // which would explain the missing answer without any SINTRAN fault.
                "7635", "7666", "7667",
                "11433", "11447", "11450", "11451",
                "11453", "11467", "11470", "11471",
                "12026", "7604", "7606",

                // ══════════════════════════════════════════════════════════════
                // THE DATA-SIDE TSB WALKER, 2026-08-22. Everything above counts
                // the INSTRUCTION-side walk (012207B-012324B) and its exits
                // (012406B-012414B). The run that ends in `ND-500(0) timeout`
                // faults on the DATA side - two addresses in strict alternation,
                // ~45580 times each, LADDR=0x0800164C and LADDR=0x00000030 - and
                // NONE of the data walker's own words were ever counted. That is
                // the hole this block closes.
                //
                // The walker is 012067B-012207B. It cannot loop forever on its
                // own: every path ends either at a TSB WRITE (success) or at one
                // of nine ESCAPE EXITS. Each escape ORs a DISTINCT literal into
                // AM#27 - the microcode numbers its own failure reasons - so the
                // counts alone say which failure it is, with nothing inferred:
                //
                //   012375B  AM#27 |= 0     -> 012421B
                //   012376B  AM#27 |= 1     -> 012421B
                //   012377B  AM#27 |= 2     -> 012421B
                //   012400B  AM#27 |= 4     -> 012421B
                //   012401B  AM#27 |= 5     -> 012421B
                //   012402B  AM#27 |= 13B   -> 011170B
                //   012403B  AM#27 |= 16B   -> 011170B
                //   012404B  AM#27 |= 17B   -> 011170B
                //   012405B  AM#27 |= 22B   -> 011146B  (the protect-class arm)
                //
                // And the two SUCCESS words - the only two D,DTSB writes in the
                // whole store:
                //   012154B  the plain (hashed-slot) TSB write; the arm that
                //            follows it ZEROES DSTSB at 012157B, emptying the
                //            sequential buffer
                //   012170B  the SEQUENTIAL arm's TSB write, followed by
                //            AL#33 := DCINHLU + 1 (012171B) and DSTSB := AL#33
                //            (012175B) - i.e. append at the top, then bump it
                //
                // What the counts decide, with no further reading:
                //   * if an ESCAPE count is ~45580, the walk never writes a TSB
                //     entry at all and the reason code names why;
                //   * if 012154B/012170B is ~45580, the walk DOES write an entry
                //     every time and the restart still misses - which would make
                //     it a write-slot/tag problem (our D,DTSB always writes the
                //     HASHED slot; the sequential section is never written);
                //   * the branch words 012152B/012153B say which arm was chosen,
                //     and 012164B-012167B whether the FAS2 arm bailed back.
                //
                // NOT a hash collision between the two addresses - that was
                // computed, not assumed: with Cseg=0x20 and Domr=0 they hash to
                // adjacent slots (p and 1^p), so they cannot evict each other.
                "12067", "12110", "12111", "12112",
                "12116", "12117", "12120", "12121",
                "12124", "12127", "12131", "12133",
                "12135", "12140", "12145",
                "12152", "12153", "12154", "12157",
                "12164", "12165", "12166", "12167",
                "12170", "12175",
                "12375", "12376", "12377", "12400", "12401",
                "12402", "12403", "12404", "12405",
                "12421", "11170", "11146",
            };
            TestContext.Out.WriteLine("----- fault-classification execution counts -----");
            for (int i = 0; i < faultWords.Length; i++)
            {
                int addr = Convert.ToInt32(faultWords[i], 8);
                TestContext.Out.WriteLine($"  {faultWords[i]}B = {_adapter.Cpu.ExecCount[addr]}");
            }

            // The TSB walk's CALL-restart decision (012334B-012337B / 011370B)
            // and the CALL's own AM#37 := 0 word (002346B). The question this
            // answers: when the user program's CALL faults on its callee page,
            // does the walk restore P from the mid-instruction anchor AM#36, or
            // does AM#37 arrive non-zero so the restore is skipped and a stale
            // P reaches the context save?
            if (_adapter.Cpu.CallRestartTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- CALL restart decision (last 64) -----");
                for (int i = 0; i < _adapter.Cpu.CallRestartTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.CallRestartTrail[i]);
                }
            }

            // Which context SAVE wrote the P that a later START hands back, and
            // which restart selector fed it (011074B A,SP vs 011076B AM#37).
            if (_adapter.Cpu.CtxPTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- context P save/load (last 96) -----");
                for (int i = 0; i < _adapter.Cpu.CtxPTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.CtxPTrail[i]);
                }
            }

            if (_adapter.Cpu.PTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- AD,PC transfers (P loads) -----");
                for (int i = 0; i < _adapter.Cpu.PTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.PTrail[i]);
                }
            }

            if (_adapter.Cpu.TrapTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- microcode trap trail (S2 forcing bits) -----");
                for (int i = 0; i < _adapter.Cpu.TrapTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.TrapTrail[i]);
                }
            }

            if (_adapter.Cpu.FaultTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- MM fault trail -----");
                for (int i = 0; i < _adapter.Cpu.FaultTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.FaultTrail[i]);
                }
            }

            // ── The DMM write-vs-lookup ring (2026-08-22). The walker demonstrably
            // WRITES a TSB entry on every one of its ~44673 walks (012154B) and
            // the very next lookup still misses, so the only thing left is a
            // mismatch between the slot/tag the write lands on and the slot/tag
            // the restart computes. This prints both, interleaved in time:
            //   PROBE  - the walker's 012144B/012145B re-presentation, which is
            //            what fixes PresentedIndex/PresentedTag for the write
            //   WRITE  - where D,DTSB actually landed
            //   FAULT  - what the restart looked up, and whose tag held the slot
            // Compare the slot and tag fields down the three line kinds; every
            // register that feeds either computation is on each line.
            // The PRF,START sequence around the illegal dispatches. Matched to the
            // illegal-entry trail by tick: this shows WHICH start ran with P
            // mid-instruction and whether the anchor was still pending then.
            System.Collections.Generic.IReadOnlyList<string> startLog = _adapter.Cpu.Prefetch.StartLog;
            if (startLog.Count != 0)
            {
                TestContext.Out.WriteLine($"----- PRF,START sequence (first {startLog.Count}) -----");
                for (int i = 0; i < startLog.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + startLog[i]);
                }
            }

            // CALL return-address writes taken with P still on the anchor.
            System.Collections.Generic.IReadOnlyList<string> retTrail = _adapter.Cpu.RetAddrTrail;
            if (retTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- CALL return address written as the ANCHOR (002345B) -----");
                for (int i = 0; i < retTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + retTrail[i]);
                }
            }

            // THE SEGMENT-31 MON GATE (2026-08-23): the address the I-walk formed
            // for the capability and the value it read, at 012252B where the
            // microcode tests bit 15. cpu-stat now reaches a MON call and SINTRAN
            // answers "TRAP HANDLER MISSING at 37 377B", which happens exactly when
            // bit 15 is clear - so print the two numbers that decide it.
            System.Collections.Generic.IReadOnlyList<string> capGate = _adapter.Cpu.CapGateTrail;
            if (capGate.Count != 0)
            {
                TestContext.Out.WriteLine("----- segment-31 capability gate (012252B) -----");
                for (int i = 0; i < capGate.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + capGate[i]);
                }
            }
            else
            {
                TestContext.Out.WriteLine("----- segment-31 capability gate: NEVER REACHED 012252B -----");
            }

            // Every dispatch of the illegal entry 000453B - what actually kills
            // cpu-stat. Rare, so the list holds all of them.
            System.Collections.Generic.IReadOnlyList<string> illegalTrail = _adapter.Cpu.IllegalTrail;
            if (illegalTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- illegal-entry (453B) dispatches -----");
                // (the capability-gate trail is printed unconditionally below)
                for (int i = 0; i < illegalTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + illegalTrail[i]);
                }
            }

            // The walker's own branch decisions (ND500UC_WALKTRAIL): operands,
            // resolved condition and both candidate successors per decision word.
            System.Collections.Generic.IReadOnlyList<string> walkTrail = _adapter.Cpu.WalkTrail;
            if (walkTrail.Count != 0)
            {
                TestContext.Out.WriteLine("----- data-walker branch trail -----");
                for (int i = 0; i < walkTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + walkTrail[i]);
                }
            }

            System.Collections.Generic.List<string> dmmTrail = _adapter.Cpu.Regs.Dmm.Trail;
            if (dmmTrail.Count != 0)
            {
                TestContext.Out.WriteLine($"----- DMM write-vs-lookup ring (last {dmmTrail.Count} of {_adapter.Cpu.Regs.Dmm.TrailNext}) -----");
                for (int i = 0; i < dmmTrail.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + dmmTrail[i]);
                }
            }

            // ALWAYS PRINT THE DENOMINATOR WHEN THE WATCH IS ARMED, even at zero (2026-09-22).
            // This used to print nothing at all unless a row was kept, which makes "no section in
            // the output" mean either "nothing hit the range" or "this code was never reached" -
            // and those are opposite answers. A run on 2026-09-22 armed the watch over three
            // swapper segment descriptors, got no section, and the zero could only be trusted
            // after checking that the lines printed immediately before and after it were there.
            // An armed instrument states its result, including zero. See memory
            // count-the-attempt-not-just-the-outcome.
            if (_adapter.Cpu.WatchLow <= _adapter.Cpu.WatchHigh)
            {
                TestContext.Out.WriteLine(
                    $"----- data watch 0x{_adapter.Cpu.WatchLow:X8}..0x{_adapter.Cpu.WatchHigh:X8}: "
                    + $"{_adapter.Cpu.WatchHits} hit(s), {_adapter.Cpu.WatchLog.Count} row(s) kept -----");
                for (int i = 0; i < _adapter.Cpu.WatchLog.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.WatchLog[i]);
                }
            }

            // The microword lane's PHYSICAL write watch (ND500UC_PHYSWATCH), same rule.
            if (CpuND500UC.PhysWatchAddrs.Count != 0)
            {
                // "LAST n of N" because the row store is a RING: the rows below are the most
                // recent hits, not the first ones. Saying "n rows kept" would read as "these are
                // the hits" when a busy region means they are only the tail.
                TestContext.Out.WriteLine(
                    $"----- physical write watch ({CpuND500UC.PhysWatchAddrs.Count} address(es)): "
                    + $"LAST {_adapter.Cpu.PhysWatchLog.Count} of {_adapter.Cpu.PhysWatchHits} hit(s) -----");
                for (int i = 0; i < _adapter.Cpu.PhysWatchLog.Count; i++)
                {
                    TestContext.Out.WriteLine("  " + _adapter.Cpu.PhysWatchLog[i]);
                }
            }

            // ── diagnostics: how far did the user program get? ─────────────
            var micfus = MicfuSequence(trace);
            var sb = new StringBuilder("[gate5] place+run MICFU sequence: ");
            for (int i = 0; i < micfus.Count; i++) sb.Append(Convert.ToString(micfus[i], 8)).Append("B ");
            TestContext.Out.WriteLine(sb.ToString());
            CountMonRoundTrips(trace, out int announces, out int continues);
            TestContext.Out.WriteLine(
                $"[gate5] MON 377B announces={announces} MICFU 24B replies={continues} " +
                $"closed round trips={Math.Min(announces, continues)}");
            TestContext.Out.WriteLine(
                $"[gate5] engine ticks total since start-swapper = {_adapter.Cpu.TickCount - ticksAtStart}, " +
                $"final P=0x{_adapter.Cpu.Regs.P:X8} S2=0x{_adapter.Cpu.Regs.S2:X} " +
                $"Mpc={Convert.ToString(_adapter.Cpu.State.Mpc, 8)}B idle={_adapter.EngineIdle}");
            DumpConsole("gate5");

            // ── the gate ───────────────────────────────────────────────────
            // Deliberately staged so a failure names the FIRST thing that broke.
            StepAssert(swapDone >= 0, "DEFINE-SWAP-FILE returned to the N500: prompt");
            StepAssert(placeDone >= 0, "PLACE-DOMAIN CPU-STAT returned to the N500: prompt");
            Assert.That(placeText.Contains("SWAPPING SPACE NOT AVAILABLE"), Is.False,
                $"the ND-500 swap file was not accepted. DEFINE-SWAP-FILE said:\n{swapText}\nPLACE said:\n{placeText}");
            Assert.That(placeText.Contains("NO SUCH FILE NAME"), Is.False,
                $"PLACE-DOMAIN could not find (SYSTEM)CPU-STAT:DOM on the pack. Console said:\n{placeText}");
            // THE WALL, MEASURED EVERY RUN - named exactly rather than left to
            // read as a blind timeout. PLACE-DOMAIN reaches the real swapper,
            // which runs thousands of microwords of REAL macrocode and then
            // stops on the first macro opcode this engine has no map row for:
            //   ILLEGAL INSTRUCTION CODE at program address: 1  <addr>B
            //   (shadow process 5SWAP)
            // The engine's own decode names the opcode in the DumpEngineState
            // line above, and the byte at that PSEG offset corroborates it off
            // the pack independently.
            //
            // History of this wall - each entry is where the swapper stopped,
            // and every one of them was closed by CARVING the entry out of
            // CONT-STORE-10611 and oracle-verifying it, never by guessing:
            //  - 2026-08-18, P = 0x08000CD4, opcode 101B = BI TEST. NOT a
            //    missing map row but a missing OPERAND CLASS: entry 000033B is
            //    `ALU,AND A,BMR ORB TYP,BY COND,MZRO`, and BMR is loaded by the
            //    operand fetch, not by the microprogram. Closed by P4 - the BI
            //    bit-address EA (`ea = base + d + INT(index/8)`) + the BMR load
            //    (`bn = 7 - REM(index/8)`), RowFlags.BitOperand, pinned by
            //    BitOperandOracleTests (26 differential cases incl. the
            //    manual's own p.133 worked example).
            //  - 2026-08-19, P = 0x08000D34, opcode 177021B = BI2 INV -> entry
            //    000042B. The BI member of the INV family; no general operand,
            //    so a plain row + oracle (Oracle_BiInv, 8/8).
            //  - 2026-08-19, P = 0x08000D68, opcode 122B = W SWAP (ch.10.8,
            //    `<op1> ::= <op2>`). Entry NOT yet carved - the SWAP family is
            //    one of the P5 holes.
            StepAssert(runDone >= 0, "RUN returned to the N500: prompt");
            Assert.That(placeText.Contains("ILLEGAL INSTRUCTION CODE"), Is.False,
                "the swapper hit an unmapped macro opcode during PLACE-DOMAIN. The engine's own " +
                $"decode is printed above as '[after place-domain] last decoded opcode'. Console said:\n{placeText}");

            // Diagnostic (2026-09-02): the microword CS ring. If the ND-500 CPU
            // locked (interface timeout), the last entries show the microcode loop
            // the engine is stuck in - e.g. the 07744B trap-38 stall.
            ushort[] csRing = _adapter.Cpu.CsRing();
            System.Text.StringBuilder csDump = new System.Text.StringBuilder("[gate5] CS ring tail (oldest->newest, octal): ");
            int csShow = csRing.Length < 90 ? csRing.Length : 90;
            for (int ci = csRing.Length - csShow; ci < csRing.Length; ci++)
            {
                csDump.Append(System.Convert.ToString(csRing[ci], 8)).Append(' ');
            }
            TestContext.Out.WriteLine(csDump.ToString());

            // The win condition: the program's own output. 'CPU number' is the
            // first writeln in cpu-stat.pasc after the leading blank line.
            Assert.That(runText.Contains("CPU number"), Is.True,
                $"cpu-stat's first writeln must reach the console. Console said:\n{runText}");
            Assert.That(runText.Contains("Generated"), Is.True,
                $"cpu-stat must run all the way to its last writeln. Console said:\n{runText}");
        }

        /// <summary>
        /// Counts the swapper's MON round trips in a strobe trace.
        /// <para>
        /// An ANNOUNCE is the microcode writing the monitor-call answer record
        /// into the message: STOPR := 1 (MOCALL) and MCNO := 377B, at the
        /// message base the activate established. A CONTINUE is SINTRAN's
        /// reply, seen as the engine reading MICFU = 24B (3MONCO, "continue
        /// after monitor call"). A CLOSED round trip needs both.
        /// </para>
        /// </summary>
        private static void CountMonRoundTrips(List<Nd3022TraceEntry> t, out int announces, out int continues)
        {
            announces = 0;
            continues = 0;
            uint msgBase = 0;
            bool stoprSeen = false;
            for (int i = 0; i < t.Count; i++)
            {
                var e = t[i];
                if (e.Op == Nd3022Op.ResetActivate)
                {
                    msgBase = 0;
                    stoprSeen = false;
                    continue;
                }
                if (e.Op == Nd3022Op.DmaRead)
                {
                    if (msgBase == 0 && e.Address != 0)
                    {
                        msgBase = e.Address;
                    }
                    if (msgBase != 0 && e.Address - msgBase == N5MessageOffsets.MICFU && e.Value == 0x14)
                    {
                        continues++;                        // MICFU 24B = 3MONCO
                    }
                    continue;
                }
                if (e.Op != Nd3022Op.DmaWrite || msgBase == 0)
                {
                    continue;
                }
                long o = (long)e.Address - msgBase;
                if (o == N5MessageOffsets.STOPR && e.Value == 1)
                {
                    stoprSeen = true;                       // STOPR := 1 = MOCALL
                }
                else if (o == N5MessageOffsets.MCNO && e.Value == 0xFF && stoprSeen)
                {
                    announces++;                            // ... MCNO := 377B completes the announce
                    stoprSeen = false;
                }
            }
        }
    }
}
