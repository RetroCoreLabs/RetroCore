//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100SintranNd500BootHarnessTests.cs
// PURPOSE: Full-system AUTOMATED SINTRAN III boot -> login -> ND-500 monitor ->
//          status / start-swapper harness, headless and captured for analysis.
//
//   Reproduces (line-for-line) the known-good interactive boot from
//   ND/SINTRAN-L - 2026/RetroCore.ini:
//       cpu config --cpu=ND100CX --mms=MMS2 --fpp=FPP48 --memory=2048   (== ND100Machine defaults)
//       device add FX 0 / SMD 0 / HD 0 / nd500 0 / TERM 5 / TERM 6 / TERM 7
//       attach bd0 HDD/BIGDISK0-L.IMG
//       boot bd0            (raw block-0 boot; README: works on SINTRAN L/M, not K)
//
//   The operator dialogue is driven exactly as a human does it (captured live
//   by Ronny 2026-07-18):
//       - wait for the banner line "SINTRAN III RUNNING"
//       - ~1 s settle, then ESC (0x1B) wakes the login prompt
//       - "ENTER " -> type user "system"
//       - "PASSWORD:" -> empty (just CR, no password on this image)
//       - "OK" then the "@" command prompt
//       - "@nd-500" -> the "N500:" monitor prompt (ND-500/5000 MONITOR J04)
//       - "status"        -> "> Loading Control Store" / "> Loading Swapper" / flag dump
//       - "start-swapper" -> no visible output, returns to "N500:"
//
//   WHY: Ronny observed that after start-swapper, N500: LIST-ACTIVE-PROCESSES
//   shows proc 1 / magic 0 / NO process name - i.e. the start-swapper messages
//   appear to be ANSWERED "correct" by the emulated 3022/servicer but no swapper
//   actually runs on the ND-500. This harness makes that reproducible and
//   captures the console transcript + the emulated ND-500 CPU/servicer state so
//   the answered-vs-actually-started question can be analysed off a fixed run
//   instead of by hand.
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test Emulated.Tests --filter "FullyQualifiedName~Nd100SintranNd500BootHarnessTests"
//
// The 75 MB SMD image is NOT a committed git asset (too large). It is mounted
// from a WRITABLE SCRATCHPAD COPY so the real image is never written by SINTRAN;
// if the copy is absent the test is Ignored (never a red failure on CI).
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;   // SystemBusAdapter
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;     // Registers, StopMode
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine; // MachineEnvironment
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;  // GenericMachineMemory
using RetroCore.CPU.ND500;   // CpuND500
using RetroCore.CPU.ND500.Servicer; // Nd500CpuProcessBridge
using RetroCore.Buses.NDBus;   // NDBusND500IF, NDBusDeviceBase
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;               // Numeric, Logger
using RetroCore.Machines.ND100; // ND100Machine
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    [NonParallelizable] // boots a full machine on wall-clock-paced RTC; parallel runs starve the timing
    [Explicit("Long-running full-system boot: boots SINTRAN III L from the BIGDISK0 SMD image and drives the ND-500 monitor")]
    public class Nd100SintranNd500BootHarnessTests
    {
        // BIGDISK0-L.IMG location. Override with RETROCORE_BIGDISK0L; falls back to the
        // standing D:\ copy (same pattern as Nd100EthernetIIOracleDramDumpTests). The mount
        // below is FROM DATA (in-memory, non-destructive to the file), so SINTRAN's pack
        // writes during boot/login never touch the image. The previous hardcoded path
        // pointed into a deleted session scratchpad, which silently skipped these tests.
        private static readonly string ImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L.IMG");

        /// <summary>
        /// A SECOND pack, used only by the CPU-STAT tests, because the default pack does not carry
        /// the domain they run. VERIFIED with ndtool 2026-08-24:
        ///     BIGDISK0-L.IMG          FLOPPY-USER has 0 files, no CPU-STAT anywhere
        ///     BIGDISK0-L-CPUSTAT.IMG  (SYSTEM)CPU-STAT:DOM;1  38912 bytes, 19 pages
        ///                                (UTILITY)LINKAGE-LOAD-H02:UTIL;1
        /// The CPU-STAT.DOM on it is byte-identical to the preserved copy at
        ///   NDInsight/SINTRAN/ND500-APPS/CPU-STAT/files/CPU-STAT.DOM (38912 bytes).
        /// Override with RETROCORE_BIGDISK0L_CPUSTAT. Put a file on a pack with:
        ///   ndtool.exe --put &lt;hostfile&gt; SYSTEM/CPU-STAT:DOM &lt;image&gt;
        /// (norskdata-ndfs/ndfs-c/build/ndtool.exe - see the ndfs-disk-tool note).
        /// </summary>
        private static readonly string CpuStatImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L_CPUSTAT") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L-CPUSTAT.IMG");

        /// <summary>
        /// The pack carrying the WHOLE ND-500 program corpus, used by every
        /// "...UnderRealSintran..." test. VERIFIED with ndfs 2026-08-27 - it is a strict
        /// SUPERSET of <see cref="CpuStatImagePath"/>, so pointing the existing CPU-STAT and
        /// LED-FORTRAN tests at it changes nothing about what they mount:
        ///     (SYSTEM)CPU-STAT:DOM              38912    19p
        ///     (SYSTEM)LED-FORTRAN-A01:DOM     1302269   636p
        ///     (SYSTEM)CONVERT-DOM-A03:DOM      339968   166p
        ///     (SYSTEM)CAT-CAT5-B06:DOM         280957   138p
        ///     (SYSTEM)PLANC-500-G00:DOM       1050031   513p
        ///     (SYSTEM)NC-A06:DOM               333041   163p
        ///     (SYSTEM)AUTOMAKE-500-C00:DOM     108544    53p
        ///     (SYSTEM)CODE-COVERAGE:DOM         67637    34p
        ///     (SYSTEM)SWAP-FILE:DATA                1  2000p   contiguous, the swap area
        ///     (SYSTEM)LINKAGE-LOAD-H02:PSEG    123989    61p
        ///     (SYSTEM)LINKAGE-LOAD-H02:DSEG   2184977  1067p
        ///     (SYSTEM)DESCRIPTION-FILE:DESC     22528    11p
        /// <para>
        /// LINKAGE-LOAD-H02's segment files are present and it STILL cannot be placed from
        /// here - its name is not in this pack's DESCRIPTION-FILE:DESC (which holds LED-B03,
        /// SCRATCH-DOMAIN and SCRATCH-SEG-01). Copying PSEG/DSEG onto a pack is not installing
        /// a domain; registration is a separate step. Place it from the distribution floppy
        /// instead - see <see cref="Nd500_PlaceDomain_FromNllFloppy_Capture"/>.
        /// </para>
        /// Falls back to <see cref="CpuStatImagePath"/> if this pack is absent, so a box that
        /// only has the smaller pack still runs CPU-STAT and LED-FORTRAN.
        /// </summary>
        private static readonly string DomainsImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L_DOMS") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L-ALLDOMS.IMG");

        /// <summary>
        /// The pack BIGDISK0-L-ALLDOMS.IMG was built from, kept as a fallback.
        /// </summary>
        /// <remarks>
        /// ALLDOMS is DOMS plus the five programs that were on no pack at all - LED-NEW,
        /// LINKER-B01, TEST-REAL, FILE-COMPARE and BM-FILERE-B02 - written in from the preserved
        /// bundle and VERIFIED BY READ-BACK from the saved image (exact byte counts,
        /// prefix-identical to the host files). 16,430 pages still free afterwards, so nothing
        /// was written against a quota edge.
        /// </remarks>
        private static readonly string DomainsImagePathFallback =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L_DOMS_BASE") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L-DOMS.IMG");

        /// <summary>
        /// The pack this particular test actually mounted. Chosen in Setup from the test's own
        /// name (see there) and used for the mount AND for every capture file the test writes, so
        /// a transcript always sits beside the pack that produced it.
        /// </summary>
        private string _mountedImagePath = ImagePath;

        // NLL distribution floppy (volume 210319H02-XX-01D, user FLOPPY-USER, ND-500 domain
        // LINKAGE-LOAD-H02 with :PSEG/:DSEG/:LINK + DESCRIPTION-FILE:DESC). Provided by Ronny.
        // Mounted on fd0 as a WRITABLE SCRATCHPAD COPY so ENTER-DIRECTORY (which marks the pack
        // "entered" and may write directory metadata) never touches the original in Downloads.
        // This is the phase-D prerequisite from
        //   NDInsight/SINTRAN/ND500/ND500-DOMAIN-HANDLING-TEST-COMMAND-SEQUENCE.md
        // The media file name is the ND volume label 210319H02-XX-01D (the NLL distribution floppy),
        // not the earlier "ND-disk-00042.img" placeholder path which no longer exists on this host.
        // RESOLVED AT RUN TIME (2026-08-27): the hardcoded Downloads path was dead - the
        // media now lives in Downloads\OLD - and so was the scratchpad copy below it, whose
        // whole directory has been deleted. Neither failure was loud: the floppy simply never
        // mounted and LINKAGE-LOAD-H02 then could not be placed, which reads exactly like an
        // emulator defect. See Nd500TestMedia for the candidate order.
        private static readonly string? NllFloppySource = Nd500TestMedia.NllFloppy;
        // The WRITABLE working copy. ENTER-DIRECTORY marks a pack "entered" and may write
        // directory metadata, so the distribution media is never mounted directly.
        private static readonly string NllFloppyPath = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "retrocore-nd500-media", "210319H02-XX-01D.img");

        /// <summary>
        /// The LED distribution floppy (ND-211160B03), mounted on the SECOND floppy unit.
        /// </summary>
        /// <remarks>
        /// NOT because this fixture tests LED. The domains pack's DESCRIPTION-FILE hard-codes LED's
        /// own distribution directory - three references are in the pack bytes:
        ///   (211160B03-XX-01D:FLOPPY-USER)SCRATCH-SEG-01 / LED-B03 / the bare directory
        /// so the LINKAGE-LOADER asks for (211160B03-XX-01D:FLOPPY-USER)SEGMENT-D002-S01 when it
        /// needs a scratch segment, gets DIRECTORY NOT ENTERED, and then fails EXIT with
        /// "Illegal physical segment". ND's own LED install (PD sheet ND-211160-2-EN section 2)
        /// STARTS by entering that directory, so mounting it follows the vendor procedure.
        /// The floppy carries the missing files: SCRATCH-SEG-01:LINK/:DSEG(1029 b)/:PSEG(5 b).
        /// Override with RETROCORE_LED_FLOPPY_IMAGE.
        /// </remarks>
        private static readonly string? LedFloppySource = FirstExisting(
            System.Environment.GetEnvironmentVariable("RETROCORE_LED_FLOPPY_IMAGE"),
            System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), "211160B03-XX-01D.img"));

        /// <summary>Writable working copy of the LED floppy - the distribution media stays pristine.</summary>
        private static readonly string LedFloppyPath = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "retrocore-nd500-media", "211160B03-XX-01D.img");

        /// <summary>First candidate path that exists, or null. Nulls and blanks are skipped.</summary>
        private static string? FirstExisting(params string?[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                string? c = candidates[i];
                if (!string.IsNullOrWhiteSpace(c) && System.IO.File.Exists(c)) return c;
            }
            return null;
        }

        // ND-500 side memory for the attached CpuND500 (MPM/segment space). 16 MB
        // mirrors the interface's shared-memory model; generous for CS + swapper.
        private const uint Nd500MemBytes = 16u * 1024u * 1024u;

        private const int BatchCycles = 200_000; // CPU cycles per Run() pump between console polls

        private const char ESC = (char)0x1B;

        // ── Bug B experiment (2026-07-18): app-vs-harness timing fidelity ──
        // The stall reproduces ONLY under the harness; `status` completes in
        // RetroCore.exe. The hand-off blamed continuous-vs-batched driving, but
        // the app ALSO batches (RetroEmulation Run(PC, cycles_pr_frame*2); ND100
        // cycles_pr_frame=500_000). The REAL divergence found in code:
        //   1) RTC pacing: MachineEnvironment.Test => DETERMINISTIC RTC (fires
        //      every 10150 CPU ticks, ND100Memory.cs:120 / NDBusRTC.cs:166); the
        //      app runs WALL-CLOCK RTC (fires every 20 ms real time). Deterministic
        //      mode makes SINTRAN see the level-13 clock ~100x more often per
        //      instruction than the app - any RTC-tick-based timeout in the ~30 s
        //      CS-load verify blows its budget.
        //   2) The Thread.Sleep(1) + 200k batch throttles the emulated CPU far
        //      below the app's real-time speed, compounding (1) in wall-clock mode.
        // These fields let the harness MATCH the app: wall-clock RTC + a large,
        // sleep-free pump. If `status` then completes, Bug B is a harness-fidelity
        // artifact, NOT a product bug.
        private bool _appLikeTiming = true;      // match RetroCore.exe timing
        private int _batchCycles = BatchCycles;  // Pump() batch size (raised under app-like timing)
        private int _pumpSleepMs = 1;            // inter-batch yield (0 under app-like timing)

        // ── Bug B discriminator #2 (2026-07-18): does the REAL CpuND500 attach cause the stall? ──
        // The app-like-timing experiment REFUTED the RTC/run-model hypothesis (status
        // still stalls). The remaining structural difference: this harness attaches a
        // REAL CpuND500 via AttachRealCpu, which "disables the emulated SINTRAN MON
        // layer outright" (NDBusND500IF.cs:1183-1184). RetroCore.exe attaches NO real
        // CPU (the default SimulatedND500 is #if SIMULATED_ND500, normally off) - it
        // relies on the EMULATED servicer + csStore CS-load engine inside NDBusND500IF.
        // So the app's `status` completes via the emulated layer that the harness turns
        // OFF. When _useRealCpu=false the harness matches the app (no real CPU attached);
        // if `status` then completes, the real-CPU attach is the culprit and the
        // hand-off's "stalls with both" claim does not hold under app-faithful driving.
        private bool _useRealCpu = false;        // false = match the app (emulated servicer only, no real CPU)

        // MICROWORD ORACLE LANE (2026-09-13): when RETROCORE_ND500_MICROWORD_CS names a
        // CONT-STORE-10611.DATA image, AttachRealCpuNow attaches the REAL CONT-STORE-10611
        // microcode engine (CpuND500UC) behind the same 3022 instead of the functional CpuND500,
        // running the identical ND-100-SINTRAN-forwarded flow through real microcode. This is the
        // ORACLE for diffing the functional lane against real microcode. (Its allocate-gate probe,
        // ND500UC_ALLOCGATE, was removed 2026-09-18 once the write-bit root cause was fixed.)
        private RetroCore.Buses.NDBus.CpuND500UCAdapter _microwordAdapter;

        // Stream the ND-500 (swapper) instruction trace to a file when the real CpuND500 is
        // attached (D4 swapper-crash diagnosis, 2026-07-19). Opt-in; self-limiting because the
        // swapper traps + the CPU locks after a bounded run.
        private bool _traceNd500Swapper = true;


        private ND100Machine _machine = null!;
        private NDBusND500IF _nd500if = null!;   // the 3022 interface
        /// <summary>Per-MICFU count from MessageObserved - EVERY message, before the switch.</summary>
        /// <summary>Placements whose reply carried no "CPU type" - i.e. CPU-STAT never ran.
        /// Reported in every turn-hunting verdict so "no failures" cannot mean "no attempts".</summary>
        /// <summary>The PSTP the PST watch was ARMED on, so a later report can say whether the
        /// window is still aimed at the live table. Zero means the watch was never armed.
        /// An instrument that can only report ABSENCE cannot say which absence it is.</summary>
        private uint _pstWatchArmedPstp;

        private int _placementsThatNeverRan;
        private int[]? _micfuObserved;
        /// <summary>Per-MICFU count from MessageProcessed - only the messages that reached the
        /// end of their case. The gap between the two is the finding, not the total.</summary>
        private int[]? _micfuProcessed;
        private CpuND500 _nd500cpu = null!;      // the real ND-500 CPU we run on its own thread
        private Nd500CpuProcessBridge _bridge = null!;

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();

        // ── Bug B: 3022 register-level trace (ring buffer) ──
        // The 3022 emits state-machine events (writes, RETG5, activate, mailbox dispatch)
        // via NDBusND500IF.RegisterTrace. We filter to the state-machine events (the
        // CS-load TAG/DATA strobes are far too noisy) and keep the LAST N so the post-
        // CS-load activate/finished loop is always captured regardless of download volume.
        private readonly System.Collections.Generic.Queue<string> _trace3022 = new System.Collections.Generic.Queue<string>();
        private const int Trace3022Cap = 8000;
        private readonly object _traceLock = new object();
        private long _traceSeq;

        /// <summary>Ring-buffered, filtered sink for NDBusND500IF.RegisterTrace. Keeps only the
        /// state-machine events (activate / mailbox dispatch / micro-clock / control+status+
        /// master-clear writes); drops the high-volume CS-load TAG/DATA strobe writes.</summary>
        private void AppendTrace3022(string s)
        {
            // Targeted (2026-07-19 root-cause): keep the state-machine writes INCLUDING Terminate
            // (TERM5 SETS ND500Finished - the suspected re-set) + MasterClear; drop the ~600k
            // TAG/DATA strobe writes (unfiltered OOM'd the testhost).
            bool keep = s.Contains("ACTIVATE") || s.Contains("PROCMSG") || s.Contains("MSGHDR") || s.Contains("MSGBODY")
                     || s.Contains("RETG5") || s.Contains("MARBUILD")
                     || s.Contains("LoadControlRegister") || s.Contains("LoadStatusRegister")
                     || s.Contains("Terminate")   // TERM5 -> SetStatusBits(ND500Finished)
                     || s.Contains("LoadMarX2")
                     || s.Contains("MasterClear") || s.Contains("ReturnGate")
                     || s.Contains("SetLock") || s.Contains("ReleaseLock");
            if (!keep) return;
            lock (_traceLock)
            {
                _trace3022.Enqueue($"#{_traceSeq++} {s}");
                while (_trace3022.Count > Trace3022Cap) _trace3022.Dequeue();
            }
        }
        private int _bootAddress;
        private bool _pumpedOnce;
        private bool _reparkOnSpin; // when true, re-park the ND-500 CPU if it spins un-parked at PC=0 (master-clear fix emulation)

        // ── ND-100 FULL INSTRUCTION TRACE-TO-FILE (2026-07-19, D4 offline analysis) ──
        // Ronny's directive: instead of live single-step (which fights the harness's
        // non-deterministic swapper-load timing), stream EVERY retired ND-100 instruction
        // (PC octal + bytes + disasm + regs) to a file across a WINDOW (PLACE-DOMAIN, RUN),
        // then resolve each PC offline against the SINTRAN-L symbol table
        // (SINTRAN\NPL-SOURCE\SYMBOLS\L07\SYMBOL-1-LIST.SYMB.TXT) to see EXACTLY which
        // driver / place-chain routine RUN takes and where the "well defined program"
        // precondition is decided. The base CpuBase.EnableTraceFile does the streaming;
        // we only WINDOW it (boot+login untraced = GBs avoided) and CAP it by instruction
        // count via OnOpcodeComplete so a runaway loop cannot fill the disk.
        // NOTE: CpuBase.OnOpcodeComplete is NEVER raised on the ND-100 path (OpcodeCompleted()
        // is not called from the ND-100 execute loop - verified 2026-07-19), so the cap is driven
        // off CpuRegisters.TotalInstructionsExecuted (incremented every instruction, CpuND100.cs:317)
        // and enforced per-batch inside RunUntilAnyInstrumented, NOT off the event.
        private RetroCore.CPU.ND100.CpuND100? _ndForTrace;   // the ND-100 CPU we trace
        private string _ndTraceTag = "";
        private bool _ndTraceArmed;
        private long _ndTraceStartInstr;                          // TotalInstructionsExecuted at arm
        // ND100_TRACE_AT_MON=<octal MON number>: arm an UNGATED ND-100 trace the moment the bridge
        // logs the first forwarded MON <n>, and disarm it at the next monitor-call restart (the
        // answer to that call). Built 2026-09-23 to read the LIVE S3SM5 path of the linker's 412B
        // connect: a PC gate needs the routine's address, and the static map's 412B entry (0x98DD)
        // never executes on the live monitor. The window is one call's ND-100 work (~18k
        // instructions for 412B), so the file stays small; batches are shortened while it is open
        // so the disarm lands within a few thousand instructions of the answer.
        private int _traceAtMon = -1;
        private bool _traceAtMonOpen;
        private long _traceAtMonLogSeen;   // bridge MonCallLogTotal already scanned
        private int[] _traceAtMonSeq = System.Array.Empty<int>();   // the MON numbers, in order
        private int _traceAtMonSeqIdx;
        private int _traceAtMonRestartsAtArm;
        // DISK-SAFETY cap. Each ND-100 trace line is ~250 bytes (many registers), so 8M lines = ~2 GB.
        // The 2026-07-19 8M-instruction PLACE-DOMAIN run PROVED place-domain is 100% consumed by the
        // control-store load loop (LWRTG 3.5M / OLDLO 1.6M instr, 0 place-chain visits) and never
        // escapes it - so a large window buys nothing but disk. 400k (~100 MB) captures the dispatch
        // path AND a full turn of any loop, which is all the collapsed routine-path view needs.
        // ND100_TRACE_CAP overrides it (decimal): a window armed at RUN on a long program (NC-A06's
        // compile is millions of ND-100 instructions) needs a far larger budget than the default;
        // the PC gate keeps the FILE small, the cap only bounds the run time. [2026-09-09]
        private static readonly long NdTraceInstrCap =
            long.TryParse(Environment.GetEnvironmentVariable("ND100_TRACE_CAP"), out long capEnv) && capEnv > 0 ? capEnv : 400_000;

        /// <summary>Instructions retired since the trace was armed (0 when not armed).</summary>
        private long Nd100TraceInstrCount()
        {
            if (_ndForTrace?.CpuRegisters == null) return 0;
            return _ndForTrace.TotalInstructionsExecuted - _ndTraceStartInstr;
        }

        /// <summary>Begin streaming a full ND-100 instruction trace to a scratchpad file for
        /// <paramref name="tag"/>. Closes any prior file first. The file is auto-flushed per line;
        /// the per-batch cap in RunUntilAnyInstrumented closes it at <see cref="NdTraceInstrCap"/>
        /// so a non-terminating RUN loop cannot fill the disk. Returns the file path.</summary>
        private string ArmNd100Trace(string tag, uint? gateLo = null, uint? gateHi = null)
        {
            var cpu = _machine.cpu as RetroCore.CPU.ND100.CpuND100;
            if (cpu == null) { Flush($"[TRACE {tag}] cpu is not CpuND100 - trace NOT armed"); return ""; }
            _ndForTrace = cpu;
            _ndTraceTag = tag;
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"sintran-nd100-trace-{tag}.txt");

            // Addresses come out HEX (CpuBase.Num2Str) - the offline resolver parses hex and maps to
            // octal SINTRAN-L symbol names, so the header just documents the columns.
            string gate = (gateLo.HasValue && gateHi.HasValue)
                ? $" GATED to PC [0x{gateLo:X}, 0x{gateHi:X})"
                : " (ungated)";
            cpu.SetTraceHeader($"# ND-100 instruction trace ({tag}); addresses HEX; format: ADDR BYTES DISASM | REGS;{gate}");
            cpu.EnableTraceFile(path); cpu.Tracer = cpu.CreateDisassemblyTracer(); cpu.TracingEnabled = true;              // AutoFlush StreamWriter
            cpu.SetTraceFileRange(gateLo, gateHi);  // PC-range TRIGGER: only in-range instructions are written

            _ndTraceStartInstr = cpu.TotalInstructionsExecuted;
            _ndTraceArmed = true;
            Flush($"[TRACE {tag}] armed -> {path}{gate}");
            return path;
        }

        /// <summary>Per-batch disk-safety check: if the armed trace has passed the instruction cap,
        /// close the file. Called from the pump loop so overshoot is at most one batch.</summary>
        private void Nd100TraceCapCheck()
        {
            if (!_ndTraceArmed) return;
            if (Nd100TraceInstrCount() >= NdTraceInstrCap)
            {
                _ndForTrace?.DisableTraceFile();
                _ndTraceArmed = false;
                Flush($"[TRACE {_ndTraceTag}] CAPPED at {NdTraceInstrCap} instructions - file closed early (loop did not terminate)");
            }
        }

        /// <summary>
        /// The ND100_TRACE_AT_MON window (see the fields): arms on the first bridge log line
        /// "MON &lt;n&gt;B" and disarms at the next monitor-call restart. One window per run.
        /// </summary>
        private void TraceAtMonCheck()
        {
            if (_traceAtMon < 0 || _bridge == null || _nd500if?.Servicer == null) return;
            if (!_traceAtMonOpen)
            {
                // The ring evicts from the front, so walk by the bridge's TOTAL count, not by index
                // (the first version indexed the ring and never saw a line once it was full).
                var log = _bridge.MonCallLog;
                long total = _bridge.MonCallLogTotal;
                int unseen = (int)Math.Min(total - _traceAtMonLogSeen, log.Count);
                // A SEQUENCE ("412,377"): the window opens on the first call of the LAST number that
                // follows the earlier ones in order - here the swapper's first 377B after the linker's
                // 412B, which is where SINTRAN hands the swapper the install record with the STATE
                // (MEASURED 2026-09-23: the 412B window itself never builds 0xEB28).
                string want = "MON " + Convert.ToString(_traceAtMonSeq[_traceAtMonSeqIdx], 8) + "B ";
                for (int i = log.Count - unseen; i < log.Count; i++)
                {
                    if (i < 0 || !log[i].Contains(want)) continue;
                    if (_traceAtMonSeqIdx < _traceAtMonSeq.Length - 1)
                    {
                        _traceAtMonSeqIdx++;
                        want = "MON " + Convert.ToString(_traceAtMonSeq[_traceAtMonSeqIdx], 8) + "B ";
                        Flush($"[TRACE-AT-MON] step {_traceAtMonSeqIdx} matched '{log[i].Trim()}'; now waiting for {want.Trim()}");
                        continue;
                    }
                    _traceAtMonRestartsAtArm = _nd500if.Servicer.MonitorCallRestartsSeen;
                    ArmNd100Trace($"mon{Convert.ToString(_traceAtMon, 8)}B");
                    _traceAtMonOpen = true;
                    Flush($"[TRACE-AT-MON] window OPEN on '{log[i].Trim()}' restartsSeen={_traceAtMonRestartsAtArm}");
                    break;
                }
                _traceAtMonLogSeen = total;
                return;
            }
            // ND100_TRACE_AT_MON_HOLD=<n> keeps the window open across n restarts (default 1). MEASURED
            // 2026-09-23: the install word 0xEB28 lands in the swapper's DSEG between the 412B's
            // restart and the swapper's next 377B, i.e. in the ND-100 work AFTER the call's own answer.
            int hold = int.TryParse(Environment.GetEnvironmentVariable("ND100_TRACE_AT_MON_HOLD"), out int h) && h > 0 ? h : 1;
            if (_nd500if.Servicer.MonitorCallRestartsSeen >= _traceAtMonRestartsAtArm + hold)
            {
                DisarmNd100Trace($"mon{Convert.ToString(_traceAtMon, 8)}B");
                _traceAtMonOpen = false;
                _traceAtMon = -1;   // one window per run
                Flush("[TRACE-AT-MON] window CLOSED at the call's restart");
            }
        }

        /// <summary>Stop the ND-100 instruction trace and close the file, reporting how many
        /// instructions were captured for <paramref name="tag"/>.</summary>
        private void DisarmNd100Trace(string tag)
        {
            if (_ndForTrace == null) return;
            long n = Nd100TraceInstrCount();
            if (_ndTraceArmed)
            {
                _ndForTrace.DisableTraceFile();
                _ndTraceArmed = false;
            }
            _ndForTrace.SetTraceFileRange(null, null); // clear the gate so a later ungated arm is not silently gated
            Flush($"[TRACE {tag}] disarmed; {n} instruction(s) executed in window");
        }

        [SetUp]
        public void Setup()
        {
            // WHICH PACK? The CPU-STAT tests need a pack that actually contains (SYSTEM)CPU-STAT:DOM;
            // the default one does not (verified with ndtool, see CpuStatImagePath). NUnit builds one
            // fixture instance per test and runs [SetUp] before the body, so the test cannot choose
            // its own pack from inside itself - the name is the only thing available this early.
            // Explicit and greppable beats a second near-identical fixture (no copy-paste harness).
            // Every "...UnderRealSintran..." test runs a real domain and needs the pack that
            // carries them. CpuStatImagePath now holds BOTH (SYSTEM)CPU-STAT:DOM and
            // (SYSTEM)LED-FORTRAN-A01:DOM - the name is historical, it is the domain pack.
            _mountedImagePath =
                TestContext.CurrentContext.Test.Name.Contains("UnderRealSintran", StringComparison.Ordinal)
                    ? (File.Exists(DomainsImagePath) ? DomainsImagePath
                        : File.Exists(DomainsImagePathFallback) ? DomainsImagePathFallback
                        : CpuStatImagePath)
                    : ImagePath;

            if (!File.Exists(_mountedImagePath))
                Assert.Ignore($"SINTRAN SMD image not found at '{_mountedImagePath}' - copy the pack there first. Skipping.");

            // SAY WHICH PACK, EVERY RUN. Costs one line and settles a whole class of wrong answer.
            //
            // MEASURED 2026-08-28: a run was set up with RETROCORE_BIGDISK0L pointing at a pack
            // that had a needed file written into it, and the file was still reported missing -
            // because a test whose NAME contains "UnderRealSintran" mounts DomainsImagePath
            // (RETROCORE_BIGDISK0L_DOMS) and IGNORES RETROCORE_BIGDISK0L entirely. The env var was
            // silently not the knob for this test.
            //
            // That failure is invisible by design: the wrong pack boots perfectly, SINTRAN answers
            // NO SUCH FILE NAME, and the answer is CORRECT - about a pack nobody meant to use. A
            // silently ignored knob does not look like an error, it looks like data. Printing the
            // resolved path means the transcript can always be asked "which pack was this?"
            // instead of that having to be re-derived from the fixture's naming rules.
            TestContext.Out.WriteLine($"----- pack mounted: {_mountedImagePath} -----");

            // Capture a hard crash's cause (unhandled exception on any thread) to disk.
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                try { File.AppendAllText(ProgressLog, $"[UNHANDLED {ex?.GetType().Name}] {ex?.Message}\r\n{ex?.StackTrace}\r\n"); } catch { }
            };

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // keep the long boot quiet

            // "ND" + "cpu config --cpu=ND100CX --mms=MMS2 --fpp=FPP48 --memory=2048":
            // these are exactly the ND100Machine defaults, so the bare constructor
            // already gives ND100CX / MMS2 / FPP48 / 2 MB (verified against ND100Machine.cs:70-73).
            _machine = new ND100Machine(MachineEnvironment.Test);

            // "device add FX 0 / SMD 0 / HD 0 / nd500 0 / TERM 5 / TERM 6 / TERM 7"
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("SMD", 0);   // -> controller bd0 (bus type "BD")
            _machine.CreateAndRegisterDevice("HD", 0);
            _nd500if = (NDBusND500IF)_machine.CreateAndRegisterDevice("ND500", 0); // the 3022 interface

            // ── TWO CENSUSES OF THE SAME MESSAGES, SO THEY CAN DISAGREE OUT LOUD ──────────
            // The ND-5000 session reports that `MessageProcessed` fires ONLY on the served path,
            // so any micro-function whose case returns early never reaches its subscribers - it
            // measured a MICFU tally of 23B:1 24B:1 against a MessageProcessed trace holding
            // neither. THAT IS ITS MEASUREMENT, NOT OURS, which is exactly why this subscribes to
            // BOTH events and prints both counts: if the claim is right the two columns differ and
            // we have our own evidence; if it is wrong they match and we have that instead.
            //
            // It matters for the open MON 32B question. An instrument hung on MessageProcessed
            // alone would show nothing for a micro-function that returns early, and "the message
            // carried nothing" and "the subscriber was never called" look identical from outside.
            //
            // `MessageObserved` fires for EVERY message with its MICFU BEFORE the switch, in
            // arrival order. Both are diagnostic-only and neither drives emulation. Subscribed
            // here rather than in AttachRealCpuNow because the servicer answers messages during
            // boot and login, long before any CPU is attached - subscribing later would miss them
            // and the miss would look like a quiet lane.
            var _svc = _nd500if.Servicer;
            if (_svc != null)
            {
                // Indexed by MICFU. The servicer sizes its own tally at 64 for the same reason:
                // the vocabulary runs to 46B, so 64 covers it with room to spare. Fixed arrays
                // rather than a dictionary - these fire on the message path.
                _micfuObserved = new int[64];
                _micfuProcessed = new int[64];
                _svc.MessageObserved += (msgBase, micfu) =>
                {
                    if (micfu < 64) _micfuObserved[micfu]++;
                };
                _svc.MessageProcessed += (msgBase, micfu) =>
                {
                    if (micfu < 64) _micfuProcessed[micfu]++;
                };
            }
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("TERM", 7);

            // Attach a REAL ND-500 CPU to the 3022, REPLACING the default
            // SimulatedND500 (AttachCpu detaches the old one). startRunThread:true
            // spins the CpuND500 on its own thread (the full servicer + bridge
            // model): it actually EXECUTES the loaded control-store/swapper code and
            // hits the MON/trap stops that answer the status "Loading Swapper" and
            // start-swapper messages - which the simulated CPU could not advance
            // headless. It also lets us see whether the swapper truly RUNS (PC /
            // stop-mode) vs the messages just being answered. The CPU starts in
            // WAIT (AttachRealCpu sets stopMode=WAIT), so it idles until activated.
            // DISCRIMINATOR: only attach a real CpuND500 when explicitly testing that path.
            // The app does NOT attach one, so by default (_useRealCpu=false) the harness
            // relies on the same emulated servicer + csStore CS-load engine the app uses.
            if (_useRealCpu)
            {
                var nd500mem = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, Nd500MemBytes - 1, "RAM").Build();
                _nd500cpu = new CpuND500(new RetroCore.CPU.ND500.Registers(), nd500mem);
            // Arm the demand-event ring so DumpDemandTrail can report the demand/grow counters and the
            // per-event trail. Opt-in via RETROCORE_ND500_DEMAND_TRAIL=<depth> so other tests/sessions
            // that share this fixture are unaffected. (2026-09-10; the ASI demand-zero it was built to verify was removed 2026-09-18.)
            { var _dtd = Environment.GetEnvironmentVariable("RETROCORE_ND500_DEMAND_TRAIL"); if (!string.IsNullOrEmpty(_dtd) && int.TryParse(_dtd, out var _dtdN)) _nd500cpu.DemandTrailDepth = _dtdN; }
            // Physical-write watch on the PS_ASI PTE table pages (psn11 0x007FC800 / psn12 0x007FB000),
            // opt-in via RETROCORE_ND500_PHYSWATCH_ADDR (hex) + _SPAN (hex bytes). Captures each store's
            // physical address, value and the C# writer stack, to answer whether SINTRAN's psn12 PTE store
            // lands where our MMU reads it. (2026-09-10, residency store/read-address mismatch dig.)
            { var _pw = Environment.GetEnvironmentVariable("RETROCORE_ND500_PHYSWATCH_ADDR"); if (!string.IsNullOrEmpty(_pw)) { RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddr = Convert.ToUInt32(_pw, 16); var _pws = Environment.GetEnvironmentVariable("RETROCORE_ND500_PHYSWATCH_SPAN"); RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchSpan = string.IsNullOrEmpty(_pws) ? 0x100u : Convert.ToUInt32(_pws, 16); RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchMax = 4000; RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchLog.Clear(); } }
                _bridge = _nd500if.AttachRealCpu(_nd500cpu, startRunThread: true);
            // ALL-SOURCE MPM write watch (RAM level): the only hook that sees Port A (ND-100),
            // Port B (ND-500) and direct C# writes to the same cell. Armed on the psn12 PTE cell to
            // catch the writer of 0 that clears 0x0FDC after the populate (the refault/eviction).
            // Opt-in via RETROCORE_ND500_RAMWATCH_ADDR (hex machine addr) + _SPAN. (2026-09-10.)
            { var _rw = Environment.GetEnvironmentVariable("RETROCORE_ND500_RAMWATCH_ADDR"); if (!string.IsNullOrEmpty(_rw)) { var _ram = (RetroCore.CPU.ND500.SharedMemory.WriteWatchRam)_nd500cpu.PteProbeMpmRam(); if (_ram != null) { var _off = _ram.WatchWriteAtMachineAddress(Convert.ToUInt32(_rw, 16)); var _rws = Environment.GetEnvironmentVariable("RETROCORE_ND500_RAMWATCH_SPAN"); _ram.WatchWriteSpan = string.IsNullOrEmpty(_rws) ? 8u : Convert.ToUInt32(_rws, 16); _ram.WatchWriteMax = 60000; _ram.WatchWriteLog.Clear(); Flush($"[RAMWATCH] armed machineAddr=0x{Convert.ToUInt32(_rw, 16):X8} -> offset=0x{_off:X8} span=0x{_ram.WatchWriteSpan:X} ramInstance={_ram.InstanceId}"); } } }
                // THE UNCAPPED MON TRAIL (ND500_MONLOG=<path>): every call and answer streamed to
                // a file. The bridge had this since 2026-08-25 and only the ND500UC boot harness
                // called it - an instrument with no caller on THIS lane. Wired 2026-09-02 because
                // the linkage loader's NO SUCH PAGE at EXIT happens long after the 400-entry ring
                // has scrolled, so "which call does EXIT make" had no record at all.
                _bridge.OpenMonLogFromEnvironment();
            }

            // Console capture (device 1, auto-created by the machine - not device-added).
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // "attach bd0 <img>" - mount FROM DATA (in-memory, non-destructive to the copy),
            // then "boot bd0" - raw 2048-word block-0 boot, sets runState=RUN, returns 0.
            // ── THE LINKAGE-LOADER DISTRIBUTION FLOPPY, only for the tests that need it ────
            // LINKAGE-LOAD-H02 cannot be placed from any hard pack here. Its :PSEG and :DSEG
            // ARE on BIGDISK0-L-DOMS.IMG, and PLACE-DOMAIN still answers NO SUCH DOMAIN,
            // because a domain has to be REGISTERED in that pack's DESCRIPTION-FILE:DESC and
            // a file copy does not register anything. Read out of the two description files
            // directly (2026-08-26, and re-read 2026-08-27):
            //     BIGDISK0-L-DOMS.IMG (SYSTEM)      LED-B03, SCRATCH-DOMAIN, SCRATCH-SEG-01
            //     210319H02-XX-01D.img (FLOPPY-USER)   LINKAGE-LOAD-H02, SCRATCH-DOMAIN, ...
            // So the floppy's own description file is the ONLY one on this box that names it,
            // and mounting the floppy is the supported route rather than a workaround.
            //
            // GATED ON THE TEST NAME, deliberately. A 2026-07-19 note records the NLL floppy on
            // fd0 CRASHING SINTRAN's boot (FloppyDMA + media, hard host crash). That note has
            // not been re-tested since, so if it is still true it must take down only the one
            // test that asked for the floppy - not CPU-STAT, not LED, not the corpus runs.
            // Mounted from a WRITABLE COPY: ENTER-DIRECTORY marks a pack "entered" and may
            // write directory metadata, and the distribution media must stay pristine.
            if (TestContext.CurrentContext.Test.Name.Contains("LinkageLoader", StringComparison.Ordinal))
            {
                if (NllFloppySource == null)
                {
                    TestContext.Out.WriteLine(
                        "[floppy] NO NLL distribution image found on this box - looked at " +
                        "$RETROCORE_NLL_FLOPPY_IMAGE, Downloads\\OLD and Downloads. LINKAGE-LOAD-H02 " +
                        "cannot be placed without it, so any failure below is the FIXTURE, not the emulator.");
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(NllFloppyPath)!);
                    File.Copy(NllFloppySource, NllFloppyPath, overwrite: true);
                    byte[] fd = File.ReadAllBytes(NllFloppyPath);
                    bool fdOk = _machine.AttachDeviceFile("FD0", NllFloppyPath, fd, loadBootStrap: false);
                    TestContext.Out.WriteLine(
                        $"[floppy] attach FD0 = {fdOk} ({fd.Length:N0} bytes) from {NllFloppySource}");
                    if (!fdOk)
                        TestContext.Out.WriteLine($"[floppy] attach error: {_machine.LastAttachError}");
                }

            }

            // ── FD1: THE LED DISTRIBUTION FLOPPY - ITS OWN GATE, NOT THE LOADER'S ──────────
            // This used to sit INSIDE the "LinkageLoader" gate above, which meant a test about
            // LED got no LED media. MEASURED 2026-08-31 on the two terminal-type fixtures:
            //     ERROR IN PLACE SEGMENT.  SEGMENT NAME:
            //     (211160B03-XX-01D:FLOPPY-USER)LED-B03PSEG
            //     DIRECTORY NOT ENTERED
            //     ...
            //     NO WELL DEFINED PROGRAM IN MEMORY
            // LED never started, so nothing about SET-TERMINAL-TYPE was measured - and both
            // tests still said Passed, because the shared runner asserts only that RUN returned
            // to SOME prompt. A test that cannot fail is not a test.
            //
            // WHY THE TWO FLOPPIES ARE GATED SEPARATELY. The FD0 gate exists because of a
            // 2026-07-19 note that the NLL floppy on fd0 CRASHES SINTRAN's boot, and that note
            // has never been re-tested - so its blast radius must stay exactly one test. That
            // reason says nothing at all about FD1, which is a different unit and different
            // media, so keeping FD1 inside the FD0 gate was accidental, not deliberate.
            //
            // NAME-GATED, LIKE ITS NEIGHBOUR. "LinkageLoader" needs it for SCRATCH-SEG-01;
            // "LedB03" needs it for LED-B03's own :PSEG/:DSEG. Anything else still boots with
            // no floppy at all, so the corpus runs are untouched.
            string _testName = TestContext.CurrentContext.Test.Name;
            if (_testName.Contains("LinkageLoader", StringComparison.Ordinal)
                || _testName.Contains("LedB03", StringComparison.Ordinal)
                // The abort fixture ABORTS LED, so it needs LED media just as much. Left out
                // of this list on 2026-08-31 its three abort cycles were all empty and the run
                // reported a clean "no failure" that measured nothing.
                || _testName.Contains("AbortedProgram", StringComparison.Ordinal)
                // RepeatedLedPlacement places and runs LED eight times, so it needs the
                // media most of all. Added when the fixture was written rather than after
                // a wasted run - the neighbour above records what forgetting it costs.
                || _testName.Contains("RepeatedLedPlacement", StringComparison.Ordinal))
            {
                // FD1 = same controller, unit 1 (ResolveBootDevice splits the name from the unit),
                // so this is FLOPPY-DISC-1 UNIT 1 to SINTRAN. If the machine has only one unit the
                // attach returns false and SAYS so - a finding, not a silent skip. See LedFloppySource.
                if (LedFloppySource != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LedFloppyPath)!);
                    File.Copy(LedFloppySource, LedFloppyPath, overwrite: true);
                    byte[] led = File.ReadAllBytes(LedFloppyPath);
                    bool ledOk = _machine.AttachDeviceFile("FD1", LedFloppyPath, led, loadBootStrap: false);
                    TestContext.Out.WriteLine(
                        $"[floppy] attach FD1 = {ledOk} ({led.Length:N0} bytes) from {LedFloppySource}");
                    if (!ledOk)
                        TestContext.Out.WriteLine($"[floppy] FD1 attach error: {_machine.LastAttachError}");
                }
                else
                {
                    TestContext.Out.WriteLine(
                        "[floppy] LED distribution image NOT found - the scratch segment stays "
                        + "unreachable, so an 'Illegal physical segment' below is expected and is "
                        + "the FIXTURE's missing media, not the emulator.");
                }
            }

            byte[] data = File.ReadAllBytes(_mountedImagePath);
            bool mounted = _machine.AttachDeviceFile("BD0", _mountedImagePath, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount '{_mountedImagePath}' on bd0: {_machine.LastAttachError}");
            TestContext.Out.WriteLine($"[pack] mounted {_mountedImagePath}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");

            // Bug B experiment: match the app's timing so the harness reproduces the
            // APP's CS-load behaviour (which completes), not the Test-mode artifact.
            if (_appLikeTiming)
            {
                _batchCycles = 2_000_000; // ~ the app's per-frame cycle budget, so real time elapses per RTC tick
                _pumpSleepMs = 0;         // do not throttle the emulated CPU below real-time speed

                // Flip the RTC from DETERMINISTIC (Test) to WALL-CLOCK pacing, exactly
                // as a non-Test machine does (ND100Memory.cs:120). Walk the 16-bit IO
                // device list like the machine's own helpers (no LINQ, explicit loop).
                var devs = _machine.systemBus?.GetIODevices16();
                int flipped = 0;
                if (devs != null)
                {
                    for (int i = 0; i < devs.Count; i++)
                        if (devs[i] is NDBusRTC rtc) { rtc.WallClockPacing = true; flipped++; }
                }
                TestContext.Out.WriteLine($"[app-like timing] RTC->wall-clock (flipped {flipped}), batch={_batchCycles}, sleep={_pumpSleepMs}ms");
            }
        }

        [TearDown]
        public void TearDown()
        {
            // FIRST, before any of the teardown below can throw: a probe that is not printed
            // is a run wasted, and this one costs ~50 minutes of wall clock to repeat.
            ReportSacleB44Watch();

            // FORWARDED-LANE MON MONITOR (peer's CpuND500.MonTrace, built per Ronny's instruction):
            // when ND500_MONTRACE is set, dump every forwarded MON call (seg31) with its args and the
            // shared-memory reads/writes tagged to it. For the convert this captures the MON 377B connect
            // MESSAGE for the WORKING psn10 (converter's own domain) next to the FAILING psn14 (WPD-CONV
            // output), so the differing field that leaves seg9/psn14's STATE nibble unstamped is visible
            // beside the STATE-gate root cause at 0x08002437. Inert unless ND500_MONTRACE is set.
            if (_nd500cpu != null && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ND500_MONTRACE")))
            {
                try { Flush("[MONTRACE]\n" + _nd500cpu.MonTraceReport()); }
                catch (Exception ex) { Flush($"[MONTRACE] report threw: {ex.GetType().Name}: {ex.Message}"); }
            }

            // MESSAGE-DELIVERY REPORT (Ronny's hypothesis: the NSP is a confused/ignored mailbox message).
            // servicer.MessageDeliveryReport() says CLEAN, or lists any KNOWN-but-rejected MICFU that was
            // dropped (5ERANSWER), and DroppedMessageMicfuCount is the count. Unknown MICFUs already THROW
            // (StrictUnknownMessages), so reaching NSP without a throw already rules out an unknown-type
            // message - this line tests the known-but-dropped case. Always dumped (cheap, one line).
            if (_nd500if != null && _nd500if.Servicer != null)
            {
                try { Flush($"[MSGDELIVERY] dropped={_nd500if.Servicer.DroppedMessageMicfuCount} | {_nd500if.Servicer.MessageDeliveryReport()}"); }
                catch (Exception ex) { Flush($"[MSGDELIVERY] report threw: {ex.GetType().Name}: {ex.Message}"); }
            }

            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
            if (_bridge != null)
                _bridge.Detach(); // stops the ND-500 CPU run thread

            // ── TEST ISOLATION (2026-07-29) ───────────────────────────────────────────
            // NUnit reuses ONE fixture instance for every test in a class, so instance
            // fields SURVIVE into the next test. `Pump()` keys off `_pumpedOnce`:
            //     uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            // so the SECOND test gets a brand-new machine that is never pumped at
            // _bootAddress - it "continues" from a PC that belongs to nobody.
            //
            // MEASURED on the octobus twin of this harness: running the boot test FIRST
            // leaves the next test's ND-100 console able to PRINT but unable to ACCEPT
            // KEYSTROKES, so login stalls and every later step reports STALL. The same
            // test run ALONE passes. That artefact invalidated a whole session of
            // ND-500 swapper measurements, so reset the per-test state explicitly.
            if (_machine != null)
            {
                try
                {
                    _machine.StopCpu("test teardown");
                }
                catch (Exception ex)
                {
                    // A throwing StopCpu must not mask the test's own result.
                    TestContext.Out.WriteLine($"----- TearDown: StopCpu threw: {ex.GetType().Name}: {ex.Message} -----");
                }
            }

            _bridge = null;
            _microwordAdapter = null;
            _machine = null;

            // AND THE CPU. This line was MISSING and it silently destroyed five of six runs
            // on 2026-08-27 - the exact failure the comment above warns about, one field short.
            //
            // AttachRealCpuNow() guards with "if (_nd500cpu != null) return;". With _bridge
            // nulled here and _nd500cpu left holding the DEAD CPU from the previous test, every
            // test after the first attached NOTHING to its new machine: the guard returned
            // early, _bridge stayed null, and the first _bridge dereference threw a
            // NullReferenceException. Before it threw, SINTRAN had already been talking to a
            // 3022 with no CPU behind it and printed
            //     ND-500(0) error: The Swapper stopped
            // on the console. So five programs were reported as swapper failures when the real
            // fault was that the test never attached a CPU - a MISSING INSTRUMENT reading as a
            // machine defect, and it looked completely plausible because the console message is
            // genuine SINTRAN output.
            //
            // The tell was that each one halted at the IDENTICAL PC (P1=0x0800BE6D) and that
            // CAT-CAT5-B06 passed when run ALONE. Same code, same pack, opposite results,
            // decided only by position in the batch.
            // Close the CPU's trace file BEFORE dropping the reference, or the StreamWriter
            // stays open for the life of the process and the next test cannot create its own.
            // Detach() stops the run thread; it does not touch the trace sink.
            if (_nd500cpu != null)
            {
                try { _nd500cpu.DisableTraceFile(); }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(
                        $"----- TearDown: DisableTraceFile threw: {ex.GetType().Name}: {ex.Message} -----");
                }
            }
            // OUTSIDE the _nd500cpu guard (2026-09-20): these are ND-100 counters and have
            // nothing to do with the ND-500 object, but they used to sit inside it - so on the
            // MICROWORD lane, where _nd500cpu is null, an armed RETROCORE_ND100_PCWATCH
            // reported nothing at all and read exactly like 'the address never executed'.
            // ND-100 PC-watch dump via Flush (the surfacing channel) - the shared
            // ReportSacleB44Watch dump goes to TestContext.Out which this run does NOT capture
            // (same channel artifact that hid the FSCNT probes). This surfaces the RETROCORE_ND100_PCWATCH
            // hits + register rows so the 412B connect-body (0x98DD) hit count is readable. [2026-09-12]
            {
                int _npc = RetroCore.CPU.ND100.CpuND100.DiagPcWatchCount;
                Flush($"[ND100-PCWATCH] armed={_npc} logRows={RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog.Count}");
                for (int _i = 0; _i < _npc; _i++)
                    Flush($"[ND100-PCWATCH] slot {_i} pc=0x{RetroCore.CPU.ND100.CpuND100.DiagPcWatchList[_i]:X4}"
                        + $" '{RetroCore.CPU.ND100.CpuND100.DiagPcWatchName[_i]}' hits={RetroCore.CPU.ND100.CpuND100.DiagPcWatchHits[_i]}");
                var _nlog = RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog;
                for (int _i = 0; _i < _nlog.Count; _i++) Flush("[ND100-PCWATCH] " + _nlog[_i]);
            }

            _nd500cpu = null;

            _pumpedOnce = false;
            lock (_consoleLock) _console.Clear();
        }

        // ── console plumbing ──

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock) _console.Append(c);
        }

        /// <summary>Inter-batch yield. Under app-like timing (_pumpSleepMs=0) we do NOT
        /// sleep - throttling the emulated CPU below real-time speed is exactly what
        /// diverges the harness from RetroCore.exe (Bug B). Thread.Yield keeps the
        /// ND-500 CPU run thread scheduled without stealing wall-clock from the CPU.</summary>
        private void PumpYield()
        {
            if (_pumpSleepMs > 0) Thread.Sleep(_pumpSleepMs);
            else Thread.Yield();
        }

        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        // ── machine driver ──

        /// <summary>One batch of CPU execution. First batch starts at the boot address; the
        /// rest continue from the live PC (pc=0 = "continue"), mirroring the paging harness.</summary>
        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;
            // While an ND-100 instruction trace is armed, use a SMALL batch so the per-batch
            // Nd100TraceCapCheck runs often (a 2M-cycle batch could retire ~2M gated instructions
            // - ~500 MB - before the first check). 100k caps overshoot to ~25 MB.
            // ND100_TRACE_NOCLAMP=1 keeps the full batch while armed - EXPERIMENT 2026-09-23: with the
            // clamp, the linker run hangs on 'SPECIAL-LOAD USLIB3' (runs 11/13) while the same run
            // without the trace passes (run 12); this switch tells whether the clamp is the cause.
            bool noClamp = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ND100_TRACE_NOCLAMP"));
            int cycles = _ndTraceArmed && !noClamp && _batchCycles > 100_000 ? 100_000 : _batchCycles;
            // MEASURED 2026-09-23 (runs 11/13 vs 12/19): the 100k clamp itself HANGS the linker run on
            // 'SPECIAL-LOAD USLIB3'; the same run with the trace armed and the clamp off passes. So the
            // MON-window trace below uses its own short batch only while its window is open.
            if (_traceAtMonOpen && cycles > 5_000) cycles = 5_000;
            _machine.Run(pc, cycles);
        }

        /// <summary>Pump until the whole captured console contains <paramref name="marker"/>.</summary>
        private bool RunUntil(string marker, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                if (ConsoleText().Contains(marker)) return true;
                PumpYield();
            }
            return false;
        }

        /// <summary>Pump until any marker appears in the console tail after <paramref name="fromOffset"/>;
        /// returns the index of the first marker matched, or -1 on timeout.</summary>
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
                PumpYield();
            }
            return -1;
        }

        /// <summary>
        /// Wait for the ND-100 to actually STOP, which is how a successful stop-system ends
        /// (ST0PSYS, MP-P2-N500.NPL:3759, hands over to PPWFAIL on level 14 -> STUPR, and our
        /// WAIT handler models the resulting halt as runState := OPCOM). Returns 0 once the CPU
        /// leaves RUN, -1 on timeout. Exists because stop-system produces NO console output to
        /// match on - see the call site.
        /// </summary>
        private int RunUntilStopped(int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                var st = _machine?.Dbg_Cpu?.regs.runState;
                if (st.HasValue
                    && st.Value != RetroCore.CPU.ND100.Registers.STATE.RUN)
                    return 0;
                PumpYield();
            }
            return -1;
        }

        /// <summary>Like RunUntilAny, but samples the level-12 interrupt path each batch and logs
        /// every TRANSITION so we can see WHERE completion is lost:
        ///   - 3022 STATUS (int-enable 0x01 / finished 0x08 / locked 0x20)  [Read(2)]
        ///   - the level-12 LINE the 3022 asserts                            [_nd500if.InterruptBits bit12]
        ///   - what the ND-100 machine actually aggregates                   [AggregatedInterruptBits bit12]
        /// Q7: SINTRAN detects completion via level 12, and line = pending AND enable - so if
        /// int-enable never sets, or the device never asserts bit 12, or the machine never sees it,
        /// this pinpoints which link in the chain is broken.</summary>
        private int RunUntilAnyInstrumented(int fromOffset, int timeoutMs, params string[] markers)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ushort lastStatus = 0xFFFF;
            bool lastDevL12 = false;
            bool lastAggL12 = false;
            string lastMicfu = "";
            bool first = true;
            // MICFU histogram over the whole step - answers "which messages cycle in the loop,
            // and is a 3START/StartProcess (execute) ever issued vs only memory copies?"
            var micfuCounts = new Dictionary<string, int>();
            // ND-100 PC histogram - maps the stuck loop to the carved FUNCS routine (octal 152xxx/153xxx).
            var pcCounts = new Dictionary<uint, int>();

            int reparks = 0;
            long parkedSince = -1;
            int parkedAtLength = -1;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                Nd100TraceCapCheck(); // disk-safety: close the instruction trace if it blows the cap
                TraceAtMonCheck();

                uint ndPc = _machine.cpu?.CpuRegisters?.PC ?? 0;
                pcCounts.TryGetValue(ndPc, out int pcc);
                pcCounts[ndPc] = pcc + 1;

                // HYPOTHESIS TEST (octobus LLM root cause, 2026-07-18): SINTRAN's boot
                // master-clear (5MCST) -> NDBusND500IF master-clear -> nd500Cpu.Reset(), which
                // sets stopMode=NONE + PC=0 but does NOT re-park into the microcode IDLE (WAIT)
                // state (CpuND500.ProcessControl.cs:42-43). The run thread then spins at PC=0 in
                // garbage, so the CS-load loop never completes. Emulate the FIX (master-clear
                // must re-park to idle, as AttachRealCpu does) from the harness: whenever the CPU
                // is spinning un-parked at PC=0, park it into WAIT. If status now completes, the
                // diagnosis + fix are confirmed WITHOUT touching the frozen CpuND500/NDBusND500IF.
                if (_reparkOnSpin && _nd500cpu != null && _nd500cpu.regs.PC == 0
                    && (_nd500cpu.StopMode & StopMode.WAIT) == StopMode.NONE)
                {
                    _nd500cpu.EnterStopMode(StopMode.WAIT, "");
                    reparks++;
                }

                ushort status = (ushort)_nd500if.Read(2);
                bool devL12 = (_nd500if.InterruptBits & 0x1000) != 0;   // 3022 asserts level 12
                bool aggL12 = (_machine.AggregatedInterruptBits & 0x1000) != 0; // ND-100 sees it
                string micfu = _nd500if.LastProcessedMicroFunction?.ToString() ?? "-";
                uint msgAddr = _nd500if.LastProcessedMessageAddress;

                if (micfu != lastMicfu)
                {
                    micfuCounts.TryGetValue(micfu, out int c);
                    micfuCounts[micfu] = c + 1;
                }

                if (first || status != lastStatus || devL12 != lastDevL12 || aggL12 != lastAggL12 || micfu != lastMicfu)
                {
                    TestContext.Out.WriteLine(
                        $"  [+{sw.ElapsedMilliseconds,6}ms] STATUS=0x{status:X4} "
                        + $"(int-en={(status & 0x01)} finished={((status & 0x08) != 0 ? 1 : 0)} "
                        + $"locked={((status & 0x20) != 0 ? 1 : 0)}) "
                        + $"3022.L12={(devL12 ? 1 : 0)} ND100.aggL12={(aggL12 ? 1 : 0)} "
                        + $"MICFU={micfu}@0x{msgAddr:X6}");
                    lastStatus = status; lastDevL12 = devL12; lastAggL12 = aggL12; lastMicfu = micfu; first = false;
                }

                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i])) { DumpMicfuHistogram(micfuCounts, reparks); DumpPcHistogram(pcCounts); return i; }
                }
                // STOP WAITING WHEN THE PROGRAM IS WAITING FOR US. MEASURED 2026-09-22 (LINKER-B01
                // link, stamped transcript): the program parked on its MON 1B terminal read a few
                // seconds after `run`, and this loop then sat out the FULL 240 s window before the
                // caller's prod. Four of the run's sixteen minutes were this one wait. A CPU parked
                // on a read with no console change for 3 s is not going to print anything; return
                // -1 now so the caller's IsParkedOnInput prod fires at once.
                if (IsParkedOnInput())
                {
                    if (parkedSince < 0) { parkedSince = sw.ElapsedMilliseconds; parkedAtLength = tail.Length; }
                    else if (tail.Length == parkedAtLength && sw.ElapsedMilliseconds - parkedSince >= 3000)
                    {
                        TestContext.Out.WriteLine($"  [+{sw.ElapsedMilliseconds,6}ms] parked on a terminal read for 3 s with no output - not waiting out the {timeoutMs} ms window");
                        DumpMicfuHistogram(micfuCounts, reparks); DumpPcHistogram(pcCounts);
                        return -1;
                    }
                    else if (tail.Length != parkedAtLength) { parkedSince = sw.ElapsedMilliseconds; parkedAtLength = tail.Length; }
                }
                else parkedSince = -1;
                PumpYield();
            }
            DumpMicfuHistogram(micfuCounts, reparks);
            DumpPcHistogram(pcCounts);
            return -1;
        }

        private void DumpMicfuHistogram(Dictionary<string, int> counts, int reparks)
        {
            TestContext.Out.WriteLine($"  --- MICFU histogram (distinct-run counts) during the step; reparks={reparks} ---");
            foreach (var kv in counts)
                TestContext.Out.WriteLine($"    {kv.Key}: {kv.Value}");
        }

        /// <summary>Dump the top ND-100 PCs (octal, to match the carve at 152xxx/153xxx) - identifies
        /// exactly which FUNCS routine the stuck loop is in.</summary>
        private void DumpPcHistogram(Dictionary<uint, int> pcCounts)
        {
            TestContext.Out.WriteLine("  --- ND-100 PC histogram (top 12, octal - maps to the carve) ---");
            var list = new List<KeyValuePair<uint, int>>(pcCounts);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            int n = list.Count < 12 ? list.Count : 12;
            for (int i = 0; i < n; i++)
                TestContext.Out.WriteLine($"    PC={Convert.ToString(list[i].Key, 8)}B (0x{list[i].Key:X}) : {list[i].Value}");
        }

        /// <summary>Keep the machine running for a wall-clock settle window (no marker), e.g. the
        /// ~1 s pause before ESC so SINTRAN reaches the point where ESC wakes the login prompt.</summary>
        private void RunFor(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Pump();
                PumpYield();
            }
        }

        /// <summary>Inject text into the active console, optionally followed by CR.</summary>
        private void Type(string text, bool enter = true)
        {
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

        /// <summary>Snapshot the ND-500 side so we can see whether a command actually made the
        /// ND-500 run (PC / stop-mode change) vs the 3022 message just being answered.
        /// 3022.STATUS 0x0008 = ND500Finished, 0x0020 = InterfaceLocked.</summary>
        private string Nd500StateLine(string label)
        {
            // No real CPU attached (app-faithful mode) => only the 3022 STATUS is meaningful.
            if (_nd500cpu == null)
                return $"[{label}] (no real ND-500 CPU) 3022.STATUS=0x{(ushort)_nd500if.Read(2):X4}";
            var r = _nd500cpu.regs;
            // P1 = TRAPPING P: the instruction that caused the LAST trap. PC/P is the restart
            // address and runs ahead of it, so a trap must be read against P1 (ND-05.017.01 ch.6
            // STEP 2 reads both). 0 means no trap has been raised since reset.
            // ── THE 201B CHAIN, printed here rather than as a new instrument ──────────────
            //
            // WHY THIS LINE AND NOT A NEW DUMP. Nd500StateLine is already called at attach, at
            // PLACE-DOMAIN and after RUN, so putting the chain here shows WHEN the base pointer
            // arrives - which is the actual question. A one-shot dump after the fatal could only
            // say that it was absent at the end.
            //
            // The chain was carved and fixed on the OCTOBUS lane (OCTOBUS-SWAPPER-HANDOFF-
            // 2026-07-25.md 7.7.4-7.7.7). The swapper reads a list head out of its DSEG at VA
            // 0x08026214, walks it following the link at +4, counts elements whose HALFWORD at +8
            // is 1, and calls SWPFATAL with 0o201 when that count is ZERO. The head is DERIVED
            // from a base pointer RIOM delivers to 0x08024144 and the globals initialiser copies
            // to 0x0802620C, so a null base makes the head compute as 0 + 0o44 = 0x24, which is
            // empty. After the octobus fix both cells read 0x00008800 and the head is 0x00008824.
            //
            // WE ARE ON THE ND500 LANE, so this is NOT the same instance and must not be
            // reported as one. The octobus cause was RIOM using the ND500 WORD rule (operand*2)
            // on a transport that wanted a window BYTE offset - and on THIS lane the word rule is
            // the correct one. So the two cells here answer a genuinely open question rather than
            // re-confirming a known bug:
            //   both 0x00008800 -> the base arrives and the list is still empty: something NEW.
            //   both 0        -> the same SHAPE of defect on a lane the fix did not cover.
            //   they DISAGREE -> RIOM delivered it and the initialiser did not copy it, which
            //                    neither of the other two readings would have shown.
            // TryTranslateDataForInspection is used because a plain read raises a page fault once
            // the capability walk is live, and a diagnostic must never crash its own subject.
            // "unmapped" is printed as an absence, not folded into zero - those are different
            // facts and collapsing them is how the earlier zero readings misled.
            string chain = string.Empty;
            {
                uint savedWatch = _nd500cpu.WatchRecordAddress;
                _nd500cpu.WatchRecordAddress = 0;   // do not record our own read as a guest access
                // THE COLUMN THAT MAKES THE UNFLATTERING READING DISTINGUISHABLE. Both cells
                // below read zero whether the operand mapping is misconfigured or the data
                // genuinely never arrived, so on their own they cannot separate a KNOWN defect
                // from a NEW one. The mapping can: on the ND500 3022 the derived values are
                // bytesPerUnit=2 AND windowBase=0x00420000, and with the window base left at 0
                // the swapper's RIOM lands 4 MB high in the window, reads zeros, and the list is
                // empty - the same 201B by a completely different route. "NOT CONFIGURED" is
                // reported separately again, because a path that never wires the mapping keeps
                // the ND500 field defaults instead of failing.
                chain = " | ND100MAP " + _nd500cpu.ND100MappingReport
                      + " | 201B-chain riom@0x08024144=" + Chain201Cell(0x08024144)
                      + " globals@0x0802620C=" + Chain201Cell(0x0802620C)
                      + $" riomN={_nd500cpu.RiomCount} lastRiom src=0x{_nd500cpu.LastRiomSource:X8}"
                      + $"->mapped=0x{_nd500cpu.LastRiomMappedByte:X8} dest=0x{_nd500cpu.LastRiomDest:X8}"
                      + $" hw={_nd500cpu.LastRiomHalfwords}";
                _nd500cpu.WatchRecordAddress = savedWatch;
            }
            return $"[{label}] ND-500 PC=0x{(uint)r.PC:X8} P1=0x{r.P1:X8} stopMode={_nd500cpu.StopMode} "
                 + $"3022.STATUS=0x{(ushort)_nd500if.Read(2):X4}" + chain;
        }

        /// <summary>
        /// Read one cell of the 201B base-pointer chain for the state line, without faulting.
        /// </summary>
        /// <param name="va">
        /// The ND-500 virtual address of the cell.
        /// </param>
        /// <returns>
        /// The 32-bit value in hex, or "unmapped" when that address has no translation yet -
        /// which is an ABSENCE and deliberately not printed as a zero.
        /// </returns>
        private string Chain201Cell(uint va)
        {
            if (_nd500cpu == null) return "no-cpu";
            if (!_nd500cpu.TryTranslateDataForInspection(va, out uint phys)) return "unmapped";
            return $"0x{_nd500cpu.ReadPhysicalWord32ForDiagnostics(phys):X8}";
        }

        /// <summary>DIAGNOSTIC (D4 swapper-mapping, 2026-07-19): dump the exact inputs needed to
        /// build the CpuND500 MMU mapping for the swapper - the 21B register image (so we see the
        /// real P/CAD/CED SINTRAN loaded) and every 14B RESIWR destination (where the PSEG/DSEG
        /// image was DMA'd into the ND-500 address space = MPM window offsets). The PST PFN for the
        /// swapper's program segment must be (PSEG dest &gt;&gt; 11) so its logical fetch reaches the
        /// loaded code instead of unmapped memory.</summary>
        private void DumpSwapperMapping(string label)
        {
            var sv = _nd500if.Servicer;
            Flush($"[SWAPMAP {label}] ---- 21B register image + 14B image layout ----");
            if (_nd500cpu != null)
            {
                var r = _nd500cpu.regs;
                Flush($"[SWAPMAP] CpuND500 regs: PC=0x{(uint)r.PC:X8} CAD=0x{r.CAD:X8} CED=0x{r.CED:X8} stopMode={_nd500cpu.StopMode}");
            }
            // 21B image: firstReg + regCount x (2 ND-100 words per register, high halfword first
            // per the INFERRED layout). Print register index + assembled 32-bit value so we can
            // read P (case 0), CED (case 23), CAD (case 24) - the fields ApplyRegisterBlockValue uses.
            var img = sv.ProcessZeroRegisterImage;
            ushort first = sv.ProcessZeroFirstRegister ?? 0;
            if (img == null)
            {
                Flush("[SWAPMAP] no 21B register image captured (ProcessZeroRegisterImage == null)");
            }
            else
            {
                Flush($"[SWAPMAP] 21B firstReg={first} regCount={img.Length / 2} (values: reg = hi<<16 | lo)");
                for (int i = 0; i + 1 < img.Length; i += 2)
                {
                    uint val = ((uint)img[i] << 16) | img[i + 1];
                    Flush($"[SWAPMAP]   reg[{first + i / 2}] = 0x{val:X8}  (words 0x{img[i]:X4} 0x{img[i + 1]:X4})");
                }
            }
            // 14B RESIWR image layout: the DMA targets that placed the swapper PSEG/DSEG.
            var log = sv.ResiwrLog;
            Flush($"[SWAPMAP] 14B RESIWR count = {log.Count}");
            for (int i = 0; i < log.Count; i++)
                Flush($"[SWAPMAP]   14B[{i}] dest ND500=0x{log[i].destNd500:X8}  bytes={log[i].nrbyt} (0x{log[i].nrbyt:X})");

            // Raw entry bytes of the PSEG (program) and DSEG (data) as they sit in the MPM window,
            // so we can see the actual instruction bytes the CpuND500 decodes at logical P (=0x04
            // -> physical PSEG base + 4). If these are a valid ND-500 opcode, an illegal-instruction
            // trap here means a decoder gap; if they look byte-swapped, a 14B copy endianness issue.
            // Scan EVERY 14B destination page for NON-ZERO content: this settles whether the
            // swapper CODE actually lives in the MPM image (a macro-code page we can map+execute)
            // or whether the 14B transfer was all-zero data and the real code is control-store
            // microcode (which the functional CpuND500 cannot run). Report the first non-zero
            // offset + a few bytes per page that has any content.
            int nonZeroPages = 0;
            for (int i = 0; i < log.Count; i++)
            {
                uint dest = log[i].destNd500;
                uint len = log[i].nrbyt;
                int firstNZ = -1;
                for (uint off = 0; off < len; off++)
                {
                    if (_nd500if.ReadSharedMemoryByte(dest + off) != 0) { firstNZ = (int)off; break; }
                }
                if (firstNZ >= 0)
                {
                    nonZeroPages++;
                    var sb = new StringBuilder();
                    for (int b = 0; b < 16 && (uint)(firstNZ + b) < len; b++)
                        sb.Append($"{_nd500if.ReadSharedMemoryByte(dest + (uint)(firstNZ + b)):X2} ");
                    Flush($"[SWAPMAP]   14B[{i}] dest 0x{dest:X8}: NON-ZERO at +0x{firstNZ:X} -> {sb}");
                }
            }
            Flush($"[SWAPMAP] non-zero 14B pages = {nonZeroPages} / {log.Count} (0 => swapper image is all-zero data; code is elsewhere/microcode)");

            // BROAD MPM SCAN (2026-07-19, Ronny's steer: the swapper is macro-code in its OWN
            // segment - find WHERE the L system placed it, not assume microcode). Walk the whole
            // MPM window in 2 KB pages; report contiguous runs of DENSE pages (>= 25% non-zero =
            // likely code/data) so a real swapper code segment (dense like the 87.6% domain PSEG)
            // stands out from the sparse table/zero pages. 8 MB / 2 KB = 4096 pages.
            const uint MPM_SIZE = 0x800000;   // 8 MB window
            const uint PAGE = 0x800;          // 2 KB
            uint runStart = 0; int runPages = 0; int runNZTotal = 0;
            Flush("[SWAPMAP] --- broad MPM dense-region scan (>=25% non-zero pages) ---");
            for (uint p = 0; p < MPM_SIZE; p += PAGE)
            {
                int nz = 0;
                for (uint b = 0; b < PAGE; b += 4)   // sample every 4th byte (fast enough, catches density)
                    if (_nd500if.ReadSharedMemoryByte(p + b) != 0) nz++;
                bool dense = nz >= (PAGE / 4) / 4;   // >=25% of sampled bytes non-zero
                if (dense)
                {
                    if (runPages == 0) runStart = p;
                    runPages++; runNZTotal += nz;
                }
                else if (runPages > 0)
                {
                    Flush($"[SWAPMAP]   DENSE run 0x{runStart:X6}-0x{p - 1:X6} ({runPages} pages, ~{runNZTotal * 4} non-zero bytes)");
                    DumpHead(runStart);
                    runPages = 0; runNZTotal = 0;
                }
            }
            if (runPages > 0)
            {
                Flush($"[SWAPMAP]   DENSE run 0x{runStart:X6}-0x{MPM_SIZE - 1:X6} ({runPages} pages)");
                DumpHead(runStart);
            }
            Flush("[SWAPMAP] --- end broad scan ---");

            // HUNT FOR SINTRAN'S OWN PST / PCB IN THE MPM WINDOW (2026-07-19).
            // A memory-resident MMU walk needs the PST base, and SINTRAN sends NO PSTP in the 21B
            // register image. But we know exactly what a PSTE pointing at the two page tables it
            // DMA'd must look like: PSTE = (PFN << 2) | indexMode, with the program page table at
            // 0x6E800 (PFN 0xDD) and the data page table at 0x6E000 (PFN 0xDC). Likewise a
            // capability is a 16-bit word whose low 13 bits are a PSN. So scan the window for those
            // exact PSTE values - if SINTRAN keeps a PST here, this finds its address instead of us
            // guessing one. Reports nothing if the tables are NOT in the MPM window (also a result:
            // it would mean the PST lives in ND-500 local memory or is never built here).
            Flush("[SWAPMAP] --- PST hunt: looking for PSTEs naming the known page tables ---");
            uint pfnProgTable = 0x6E800 >> 11;   // 0xDD
            uint pfnDataTable = 0x6E000 >> 11;   // 0xDC
            int hits = 0;
            for (uint a = 0; a + 3 < MPM_SIZE && hits < 40; a += 4)
            {
                uint w = ((uint)_nd500if.ReadSharedMemoryByte(a) << 24)
                       | ((uint)_nd500if.ReadSharedMemoryByte(a + 1) << 16)
                       | ((uint)_nd500if.ReadSharedMemoryByte(a + 2) << 8)
                       | _nd500if.ReadSharedMemoryByte(a + 3);
                uint pfn = w >> 2;
                if (pfn != pfnProgTable && pfn != pfnDataTable) continue;
                Flush($"[SWAPMAP]   PSTE-like @0x{a:X6} = 0x{w:X8} (PFN=0x{pfn:X}, indexMode={w & 3}, " +
                      $"{(pfn == pfnProgTable ? "PROGRAM" : "DATA")} page table)");
                hits++;
            }
            Flush($"[SWAPMAP] --- PST hunt done, {hits} candidate(s) ---");

            // IS THE SWAPPER'S DSEG ACTUALLY LOADED? (2026-07-20)
            // The earlier "no dense region at 0x24800" reading is NOT proof: the dense scan needs
            // >=25% non-zero bytes, and a 218 KB data segment that is mostly zeros with a few tables
            // sits below that threshold. So test for the DSEG's ACTUAL content instead. Signatures
            // taken from SWAPPER-K01.DSEG itself:
            //   file +0x2408C = 00 00 00 08 00 00 00 0B 00 00 00 08 ...  (the 29-entry count table)
            //   file +0x26198 = 08 00 83 D8 08 00 83 F7 08 00 84 74 ...  (the DSEG function table)
            // If the DSEG is loaded at physical 0x24800 those bytes appear at 0x24800 + offset.
            // NOTE 0x240B4/0x240BC (the RIOM source/buffer cells) are ZERO in the file too - they are
            // runtime variables - so they can NEVER be used to decide whether the DSEG is present.
            Flush("[SWAPMAP] --- DSEG presence probe (content signature, not density) ---");
            uint dsegBase = 0x24800;
            uint[] probeOffsets = { 0x2408C, 0x26198 };
            for (int i = 0; i < probeOffsets.Length; i++)
            {
                var sb = new StringBuilder();
                for (int b = 0; b < 12; b++)
                    sb.Append($"{_nd500if.ReadSharedMemoryByte(dsegBase + probeOffsets[i] + (uint)b):X2} ");
                Flush($"[SWAPMAP]   DSEG+0x{probeOffsets[i]:X5} @phys 0x{dsegBase + probeOffsets[i]:X6}: {sb}");
            }
            // Also sweep for the function-table signature anywhere in the window, in case the DSEG is
            // loaded at a DIFFERENT base than the data page table's first PFN suggests.
            int fnHits = 0;
            for (uint a = 0; a + 11 < MPM_SIZE && fnHits < 8; a += 4)
            {
                if (_nd500if.ReadSharedMemoryByte(a) != 0x08 || _nd500if.ReadSharedMemoryByte(a + 1) != 0x00) continue;
                if (_nd500if.ReadSharedMemoryByte(a + 2) != 0x83 || _nd500if.ReadSharedMemoryByte(a + 3) != 0xD8) continue;
                if (_nd500if.ReadSharedMemoryByte(a + 6) != 0x83 || _nd500if.ReadSharedMemoryByte(a + 7) != 0xF7) continue;
                Flush($"[SWAPMAP]   DSEG fn-table signature FOUND @phys 0x{a:X6} -> implies DSEG base 0x{a - 0x26198:X6}");
                fnHits++;
            }
            Flush($"[SWAPMAP] --- DSEG probe done, {fnHits} fn-table signature hit(s) ---");
        }

        /// <summary>
        /// Hex-dump the first 64 bytes of a dense MPM run so we can tell CODE from TABLES:
        /// a swapper code segment should start with plausible ND-500 opcodes (and, on the K-rev
        /// reference image, the entry pattern sits at PSEG+4), while a descriptor/PFN table shows
        /// as regular small ascending words.
        /// </summary>
        private void DumpHead(uint baseAddr)
        {
            for (int row = 0; row < 4; row++)
            {
                var sb = new StringBuilder();
                for (int b = 0; b < 16; b++)
                    sb.Append($"{_nd500if.ReadSharedMemoryByte(baseAddr + (uint)(row * 16 + b)):X2} ");
                Flush($"[SWAPMAP]     +0x{row * 16:X2}: {sb}");
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 1: prove the SMD raw-block boot actually reaches "SINTRAN III
        // RUNNING". This is the one thing the codebase could not tell us up front
        // (only the TPE floppy boot is exercised end-to-end today).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Boot_To_SintranRunning_DumpConsole()
        {
            bool running = RunUntil("SINTRAN III RUNNING", 300_000); // up to 5 min of emulated boot
            DumpConsole("boot");
            DumpMemConfig();
            Assert.That(running, Is.True, "expected the 'SINTRAN III RUNNING' banner within 5 min");
        }

        private static string Hx(ushort? v) => v.HasValue ? "0x" + v.Value.ToString("X4") : "----";

        /// <summary>Bug B diagnostic: dump SINTRAN's post-boot memory config that determines the 5MPM
        /// buffer placement. The kernel vars are LOGICAL addresses, so read them through the resident
        /// MMU (Dbg_ReadVirtualWord) - my earlier physical read hit unmapped memory. Scan every PIL x
        /// PT/APT to find the context where ENDPAGE (ENDPA=004162B=word 0x872) reads a LEGAL value
        /// (3777B=0x7FF multiport / 37777B=0x3FFF no-multiport), then read 5MBBANK(004654B=0x9AC) and
        /// ADRZERO's storage there. Window is page 2112 (> 2047), so ENDPAGE=3777B => scan never reaches
        /// it => ADRZERO low (observed word 0xDC98).</summary>
        private void LogW(RetroCore.CPU.ND100.CpuND100 cpu, string name, uint waddr)
        {
            ushort? pt = cpu.Dbg_ReadVirtualWord(waddr, false, 0);
            ushort? apt = cpu.Dbg_ReadVirtualWord(waddr, true, 0);
            TestContext.Out.WriteLine($"[MEMCFG] {name,-24} @0x{waddr:X4}  PT={Hx(pt)}  APT={Hx(apt)}");
        }

        private void DumpMemConfig()
        {
            var cpu = _machine.cpu as RetroCore.CPU.ND100.CpuND100;
            if (cpu == null) { TestContext.Out.WriteLine("[MEMCFG] cpu is not CpuND100"); return; }
            // Absolute word addresses from l07-kallsyms.txt. VALIDATION FIRST: 5FPMAILBOX should equal
            // the mailbox page - the mailbox is at word 0xDC98 = page 0x37, so 5FPMA must read ~0x37 if
            // the read mechanism is sound. ADRZERO = N500DF(0x53F7) + ADRZE(0x30) = 0x5427.
            LogW(cpu, "5FPMAILBOX (valid: pg 0x37)", 0x9242);
            LogW(cpu, "ENDPA", 0x872);
            LogW(cpu, "5MBBA.lo", 0x9AC);
            LogW(cpu, "5MBBA.hi", 0x9AD);
            LogW(cpu, "PN500D (ptr)", 0x897);
            LogW(cpu, "N500DF (base)", 0x53F7);
            LogW(cpu, "ADRZERO N500DF+0x30", 0x5427);
            LogW(cpu, "MBMEMARRAY", 0xA94);
        }

        // ─────────────────────────────────────────────────────────────────────
        // Ronny's pointer: run the ND-500 monitor's own MEMORY-CONFIGURATION command
        // ("live shared-memory map", nd-500-mon J04) - it reports what the ND-500 sees
        // as its memory setup (Local vs MPM5 banks), which directly shows whether the
        // shared-memory window is where it should be. Does NOT need `status` (which
        // stalls), so it captures the map even while CS-load is broken.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd500_MemoryConfiguration_Capture()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");

            DumpMemConfig(); // my kernel-symbol reads (for cross-check)

            // The ND-500 monitor's own memory view:
            int at = ConsoleLength();
            Type("memory-configuration");
            int done = RunUntilAny(at, 60_000, "N500:");
            DumpConsole("memcfg");
            Assert.That(done, Is.GreaterThanOrEqualTo(0), "MEMORY-CONFIGURATION returned to N500:");
        }

        // Progress log flushed to disk immediately, so a HARD testhost crash still tells us
        // which command we were on and its output (TestContext.Out is buffered and lost on crash).
        // Live progress file, because TestContext.Out is buffered until the run ends and a
        // 16-minute run shows nothing while it runs. RETROCORE_HARNESS_PROGRESS names the file;
        // unset = no file. (This used to be a hard-coded path into one session's scratchpad,
        // which no longer existed, so every Flush silently failed.)
        private static readonly string ProgressLog =
            Environment.GetEnvironmentVariable("RETROCORE_HARNESS_PROGRESS");
        private static readonly System.Diagnostics.Stopwatch RunClock = System.Diagnostics.Stopwatch.StartNew();
        /// <summary>Last <paramref name="n"/> characters of a console capture, for a failure
        /// message. Printing the whole console buries the one line that matters.</summary>
        private static string Tail(string s, int n)
            => s.Length <= n ? s : s.Substring(s.Length - n);
        private void Flush(string s)
        {
            // Every step line carries the wall-clock second it happened at, so "where did the
            // 16 minutes go" can be read off the transcript instead of guessed.
            string stamped = $"[{RunClock.Elapsed.TotalSeconds,7:F1}s] {s}";
            if (!string.IsNullOrEmpty(ProgressLog))
            {
                try { File.AppendAllText(ProgressLog, stamped + "\r\n"); } catch { }
            }
            TestContext.Out.WriteLine(stamped);
        }

        /// <summary>Type one N500: command, wait for the prompt, and echo just the output it produced.</summary>
        private void N500Cmd(string cmd, int timeoutMs)
        {
            int at = ConsoleLength();
            Flush($"=====[ N500: {cmd} ]===== (entering)");
            Type(cmd);
            int done;
            try
            {
                done = RunUntilAny(at, timeoutMs, "N500:");
            }
            catch (Exception ex)
            {
                Flush($"[!! '{cmd}' THREW: {ex.GetType().Name}: {ex.Message}]\r\n{ex.StackTrace}");
                throw;
            }
            string tail = ConsoleText();
            Flush(tail.Length > at ? tail.Substring(at).TrimEnd() : "(no output)");
            if (done < 0) Flush($"[!! '{cmd}' did NOT return to N500: within {timeoutMs}ms]");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Ronny's sequence: PROCESS-STATUS / LOAD-SWAPPER / START-SWAPPER / WHO-IS-ON
        // / LIST-ACTIVE-PROCESSES / PROCESS-STATUS - to see whether the swapper shows
        // up as a named/active process after the CS-load fix.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd500_ProcessCommands_Capture()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");

            // Carve (nd-500-mon-j04.prog:1416): LOAD-SWAPPER takes a File name arg (SWLOD 7B);
            // the swapper domain/file is named SWAPPER (ND500-STATUS-AND-INDEX:713). Supply it so
            // we distinguish "missing swapper file" from "implicit control-store load failing".
            N500Cmd("load-swapper SWAPPER", 120_000);
            N500Cmd("start-swapper", 60_000);
            N500Cmd("list-active-processes", 30_000);
            N500Cmd("who-is-on", 30_000);
            N500Cmd("process-status", 30_000);

            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            DumpConsole("proccmds");
        }

        /// <summary>Generic capture step: type <paramref name="cmd"/> (CR appended unless empty),
        /// wait for ANY of <paramref name="until"/> markers, and flush the produced output to the
        /// progress log. Returns the RunUntilAny index (&lt;0 = timed out). Observational - never
        /// asserts - so one run of a multi-step operator dialogue captures the whole transcript
        /// even when an intermediate prompt string is not yet known.</summary>
        /// <summary>Write the pack back out AS THE GUEST LEFT IT, to a NEW file.</summary>
        /// <remarks>
        /// The harness mounts the pack through MountFromData, which builds a MemfsStorageHandle -
        /// in-memory, with the path kept only for display. That is why a run can never corrupt the
        /// original image, and equally why every install step is lost at teardown. Exporting is the
        /// only way an install performed in a run becomes a pack you can boot again.
        ///
        /// ResolveBootDevice is public for exactly this purpose - its own doc says attaching is
        /// "only half of what a caller needs: to read the volume back as the guest left it". Never
        /// write over the SOURCE image: this always takes an explicit destination path.
        /// </remarks>
        private void ExportPack(string outPath)
        {
            if (string.Equals(System.IO.Path.GetFullPath(outPath),
                    System.IO.Path.GetFullPath(_mountedImagePath),
                    StringComparison.OrdinalIgnoreCase))
            {
                Flush($"[export] REFUSED - destination is the source image ({outPath}). Pack NOT written.");
                return;
            }

            var (ctrl, unit) = _machine.ResolveBootDevice("BD0");
            if (ctrl == null)
            {
                // Say why nothing was written. A silent no-op here would look like a clean export.
                Flush("[export] BD0 did not resolve to a controller - pack NOT written.");
                return;
            }

            long size = new System.IO.FileInfo(_mountedImagePath).Length;
            const int Chunk = 1 << 20;
            long pos = 0;
            try
            {
                using (var fs = new System.IO.FileStream(outPath, System.IO.FileMode.Create,
                           System.IO.FileAccess.Write))
                {
                    while (pos < size)
                    {
                        int want = (int)System.Math.Min(Chunk, size - pos);
                        byte[] b = _machine.StorageManager.ReadBlock(ctrl, unit, pos, want);
                        if (b == null || b.Length == 0)
                        {
                            Flush($"[export] read returned nothing at offset {pos:N0} - TRUNCATED.");
                            break;
                        }
                        fs.Write(b, 0, b.Length);
                        pos += b.Length;
                    }
                }
            }
            catch (System.Exception ex)
            {
                Flush($"[export] FAILED at offset {pos:N0}: {ex.Message}");
                return;
            }

            // Report the byte count AND the expected size, so a short write cannot read as success.
            Flush($"[export] wrote {pos:N0} of {size:N0} bytes to {outPath}"
                  + (pos == size ? " (complete)" : " *** SHORT ***"));
        }

        private int Step(string cmd, int timeoutMs, params string[] until)
        {
            int at = ConsoleLength();
            Flush($"=====[ {cmd} ]===== (wait: {string.Join("|", until)})");
            if (cmd.Length > 0) Type(cmd); else Type(""); // empty => bare CR (answer a prompt with default)
            int done = RunUntilAny(at, timeoutMs, until);
            string tail = ConsoleText();
            Flush(tail.Length > at ? tail.Substring(at).TrimEnd() : "(no output)");
            if (done < 0) Flush($"[!! did NOT reach '{string.Join("|", until)}' within {timeoutMs}ms]");
            return done;
        }

        // ── Per-command 3022 bus-activity delta (Ronny's ask: "log what the commands trigger in the
        //    nd 500 bus interface and analyse if we are responding correct"). AppendTrace3022 tags each
        //    kept event "#<seq> ...". BusDelta flushes every event whose seq is newer than the last
        //    flush, so each command's OWN interface traffic is isolated. "(no 3022 traffic)" is itself
        //    a meaningful assertion for the ND-100-cached rungs (WHO-IS-ON, LIST-DOMAIN, ...). ──
        private long _busFlushedSeq = -1;
        private void BusDelta(string label)
        {
            string[] lines;
            lock (_traceLock) lines = _trace3022.ToArray();
            var sb = new StringBuilder();
            long maxSeq = _busFlushedSeq;
            int count = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                int sp = lines[i].IndexOf(' ');
                if (sp <= 1 || lines[i][0] != '#') continue;
                if (!long.TryParse(lines[i].Substring(1, sp - 1), out long seq)) continue;
                if (seq <= _busFlushedSeq) continue;
                sb.Append("      ").Append(lines[i]).Append("\r\n");
                if (seq > maxSeq) maxSeq = seq;
                count++;
            }
            _busFlushedSeq = maxSeq;
            Flush(count == 0
                ? $"    [BUS {label}] (no 3022 traffic)"
                : $"    [BUS {label}] {count} event(s):\r\n{sb.ToString().TrimEnd()}");
        }

        /// <summary>Step + capture the 3022 bus-interface delta that command produced.</summary>
        private int StepBus(string cmd, int timeoutMs, params string[] until)
        {
            int r = Step(cmd, timeoutMs, until);
            BusDelta(cmd);
            return r;
        }

        // ─────────────────────────────────────────────────────────────────────
        // PHASE D (ND500-DOMAIN-HANDLING-TEST-COMMAND-SEQUENCE.md): the core
        // activation path. ENTER-DIRECTORY the NLL floppy on fd0, then PLACE-DOMAIN
        // the real ND-500 domain (210319H02-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02,
        // inspect its segment/process-table mapping from the ND-100 side, and RUN it
        // (expecting the NLL: prompt = activation + execution + MON-call round-trip).
        //
        // ENTER-DIRECTORY syntax carved from
        //   Installation\INSTALL-ND-LINKAGE-LOADER-AND-BACKUP-SYSTEM.md:64-70
        //   DIRECTORY NAME: <empty CR - taken from the floppy label>
        //   DEVICE NAME:    FLOPPY-DISC-1
        //   UNIT:           0
        // Verify: LIST-DIRECTORIES-ENTERED shows "FLOPPY-DISC-1 UNIT 0 : 210319H02-XX-01D".
        //
        // Fully observational (Step never asserts) so a single ~3-min run reveals the
        // exact prompts/paths; the sequence is then tightened once the transcript is known.
        // ─────────────────────────────────────────────────────────────────────
        // ─────────────────────────────────────────────────────────────────────
        // THE VENDOR INSTALL, driven through the emulated console (2026-08-31).
        //
        // WHY THIS EXISTS. The domains pack was built by COPYING FILES, and that is the whole
        // reason the linkage-loader lane fails at EXIT. Proof from the pack's own bytes -
        // (PACK-ONE:SYSTEM)DESCRIPTION-FILE:DESC is 22528 bytes, the SAME SIZE as the LED
        // floppy's, and every name stored in it still carries the FLOPPY directory:
        //     @0x00800  (211160B03-XX-01D:FLOPPY-USER)'L
        //     @0x04004  (211160B03-XX-01D:FLOPPY-USER)SCRATCH-SEG-01'
        //     @0x040C4  (211160B03-XX-01D:FLOPPY-USER)LED-B03'
        // ('  = 0x27, the documented terminator.) So it is LED's description file, transplanted
        // unchanged, and it registers NO linkage loader at all.
        //
        // ND-30.003.007:4607 says exactly what that costs: "The description file still contains
        // the definitions valid for the user the domain is copied from. This must be corrected."
        // And ND-60.136.04A ch.11 says why the damage is invisible until late - the segment entry
        // stores SNAME as "(directory:user)filename", and the prefix is not consulted until the
        // :PSEG/:DSEG are OPENED. Hence SET-DOMAIN succeeds, LOAD-SEGMENT succeeds, EXIT fails.
        //
        // THE VENDOR PROCEDURE (ND-211160-2-EN section 2; same shape in ND-210755-1-EN and
        // ND-895067-2-EN) is three phases, and COPY-DOMAIN is the step that REWRITES the stored
        // names for the destination - a file copy cannot:
        //     @ENTER-DIRECTORY,<floppy label>   DEVICE NAME: FLOPPY-DISC-n   DEVICE UNIT: u
        //     @LINKAGE-LOADER   COPY-DOMAIN  <source with (dir:user) prefix>  "<dest>"   EXIT
        //     @ND-500-MON  DEFINE-STANDARD-DOMAIN <domain> <user>\<domain>    (as SYSTEM)
        //
        // ND-30.003.007:4598 adds: copy a floppy domain to a user with NO domains. That is why
        // this does not simply COPY-DOMAIN into SYSTEM, whose description file is the broken one.
        //
        // DELIBERATELY OBSERVATIONAL. Step() does not assert, so one run prints the real prompts
        // and error text for every command. The operator sequence is guesswork until a machine
        // has answered - ND prompts differ from the manual's rendering often enough that writing
        // all of it blind and asserting would produce a red test that says nothing about WHERE it
        // went wrong. Tighten into assertions once the transcript is known.
        // ─────────────────────────────────────────────────────────────────────
        // =====================================================================
        // REPEATED PLACEMENT - the bug NO existing fixture can see (2026-08-31)
        //
        // MEASURED LIVE on a real RetroCore ND-500 lane, driven by hand over retroterm:
        //     nd cpu-stat  ->  works   (prints the full CPU-STAT report)
        //     nd cpu-stat  ->  works
        //     nd cpu-stat  ->  ND-500(0) error:      Illegal physical segment
        //     nd cpu-stat  ->  Illegal physical segment
        //     nd cpu-stat  ->  Illegal physical segment
        // and it NEVER recovers - every later placement fails, in every terminal session,
        // for every program, until SINTRAN is restarted. STOP-ND-500 does not clear it.
        //
        // WHY NOTHING CAUGHT THIS. Every other fixture in this file COLD-STARTS and places
        // ONE domain, so the whole suite only ever exercises PLACEMENT #1 - the one case
        // that always works. A bug that needs the FOURTH placement is invisible to a suite
        // in which no test ever reaches the second. Ronny, 2026-08-31: "its just a matter
        // of time before things go to hell".
        //
        // ALREADY RULED OUT, measured on the live machine at the moment of failure:
        //   * NOT swap exhaustion - LIST-SWAP-FILE-INFO showed the single part still "free",
        //     all 11610B pages, AFTER the failures had started.
        //   * NOT a full segment table - LIST-SEGMENT-TABLE-ENTRY 20B was empty.
        //   * NOT a leak - a released segment (12B) was correctly marked "(free)" with its
        //     old owner still named.
        //   * NOT an invalid segment - the failing placement own segment listed clean:
        //     "Phys. segment no.: 16B (in use) ... Owner process no.: 2B ... 13B pages".
        //   * NOT LED and NOT a user break - cpu-stat still worked after ESC out of LED.
        //   * NOT per-process - a brand new terminal session failed on its FIRST placement
        //     once the machine had turned.
        // So the guest is healthy and correct, and is rejecting a fault message WE send:
        // swapper error 22B is literally "Illegal physical segment number in a page fault".
        //
        // RESULT, MEASURED 2026-08-31, BIGDISK0-L-ALLDOMS.IMG, 4 m 26 s:
        //     [RESULT] first failing placement = none (of 10)
        // TEN clean placements in one boot, every one printing the full CPU-STAT report.
        // So REPEATED CLEAN PLACEMENT ALONE IS NOT THE TRIGGER, and this fixture stands as
        // the CONTROL that says so. The per-placement counters were flat to the message:
        // every placement cost exactly 368 messages / 143 starts / ~142 traps, and
        // lastTrapNumber stayed 38 (46B = page fault) with the same PC and address
        // throughout. Nothing accumulates, nothing drifts.
        //
        // WHAT THAT LEAVES. On the live machine the turn came after Ronny had ESC-ed out of
        // LED - his own lead: "i think it started with me trying to run led". An ABORTED
        // ND-500 program is the one thing the live session did that this loop never does.
        // Nd500_AbortedProgramThenPlacement_UnderRealSintran_FindsTheTurn (below) tests
        // exactly that, and this fixture is its control.
        //
        // This fixture makes that reproducible in-process with our own instruments attached,
        // instead of by hand on a live machine.
        // =====================================================================
        [Test]
        [Explicit("~15 min: boots once, then places a domain repeatedly until it breaks.")]
        public void Nd500_RepeatedPlacement_UnderRealSintran_FindsTheTurn()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // The CPU must be attached BEFORE any placement - PLACE-DOMAIN loads and STARTS the
            // swapper, so without a host the start is answered with an all-zero stop record and
            // the monitor prints "NOT KNOWN TRAP at program address: 0  0B".
            AttachRealCpuNow();

            // A DEFINE-SWAP-FILE definition does not survive a cold start, so it is re-issued
            // every boot even though the pack already carries the file.
            Step("give-user-space system 8000", 60_000, "@");
            Step("create-file swap-file-0:swap", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("5000", 120_000, "@");
            Step("nd-500", 60_000, "N500:", "@");
            Step("define-swap-file", 60_000, "File name", "FILE NAME", "name", "N500:");
            Step("swap-file-0", 120_000, "N500:");
            Step("exit", 60_000, "@", "N500:");

            // ---- THE LOOP. Place and run the SAME domain repeatedly in ONE boot. ----
            // "nd <domain>" is place+run in one command, which is how it was reproduced by
            // hand. Ten is comfortably past the measured turn at about four.
            const int Placements = 10;
            int firstFailure = -1;
            int placementsThatRan = 0;
            for (int i = 1; i <= Placements; i++)
            {
                int at = ConsoleLength();
                Flush($"=====[ placement #{i} ]=====");
                Type("nd cpu-stat");
                RunUntilAny(at, 180_000, "@");
                string tail = ConsoleText().Substring(System.Math.Max(0, at));
                Flush(tail.TrimEnd());

                bool broke = tail.Contains("Illegal physical segment");
                bool ran = tail.Contains("CPU type");
                Flush($"[PLACEMENT {i}] ran={ran} illegalPhysicalSegment={broke}");
                if (broke && firstFailure < 0) firstFailure = i;
                if (ran) placementsThatRan++;

                // OUR OWN ACCOUNT, PER PLACEMENT, so the turn can be watched happening rather
                // than inferred from the console after the fact. If any of these counters
                // steps differently on the placement that breaks, that is the lead.
                if (_nd500if?.Servicer != null)
                {
                    var sv = _nd500if.Servicer;
                    Flush($"[SERVICER {i}] messages={sv.MessagesProcessed} starts={sv.StartMessagesSeen} "
                          + $"trapsAttempted={sv.TrapStopsAttempted} trapsPosted={sv.TrapStopsPosted} "
                          + $"lastTrapNumber={sv.LastTrapNumber} lastTrapPc=0x{sv.LastTrapPc:X8} "
                          + $"lastTrapAddress=0x{sv.LastTrapAddress:X8}");
                }
            }

            string verdict = firstFailure < 0 ? "none" : firstFailure.ToString();
            if (_placementsThatNeverRan > 0)
                Flush($"[RESULT] WARNING: {_placementsThatNeverRan} placement(s) never ran at all - "
                      + "a 'first failing placement = none' below is about the ones that DID run.");
            Flush($"[RESULT] first failing placement = {verdict} (of {Placements})");
            DumpConsole("repeated-placement");

            // Observational on purpose for the FIRST run - the deliverable is the transcript
            // plus the per-placement counters, which say WHICH iteration turns and what our own
            // side was doing at that moment. Turn it into an assertion once the cause is known,
            // so a fix cannot regress silently.
            // The cause is known: two gaps in the order between the ND-100's thread and the ND-500's
            // (CpuND500.ProcessControl.cs). When no program runs at all, look for "ND-500(0) timeout"
            // in the transcript: SINTRAN's clock follows the PC's clock here and every ND-500
            // instruction is written to the trace, so on an overloaded PC the ND-500 is too slow.
            Assert.That(firstFailure, Is.EqualTo(-1), $"placement {verdict} of {Placements} ended in 'Illegal physical segment'");
            Assert.That(placementsThatRan, Is.EqualTo(Placements), "every placement ran the program to its report");
        }

        // =====================================================================
        // ABORTED PROGRAM, THEN PLACEMENT - testing Ronny own lead (2026-08-31)
        //
        // Nd500_RepeatedPlacement_UnderRealSintran_FindsTheTurn measured TEN clean
        // placements with no failure, so repetition alone does not break the machine.
        // The live session that DID break had one extra ingredient: a program was ABORTED.
        // Ronny: "i think it started with me treying to run led". ESC-ing out of LED gave
        //     *** N500 USER BREAK WHEN EXECUTING MONITOR CALL AT: 1 774756B ***
        // which is the ND-500 being stopped MID-MONITOR-CALL - the process is torn down
        // while a message is outstanding, which is precisely the state no clean placement
        // ever reaches.
        //
        // The shape being tested: does an aborted program leave OUR side holding state -
        // an un-answered message, a stale process number, a segment we still think is
        // mapped - that makes the NEXT page fault we send carry a physical segment number
        // the swapper rejects? Swapper error 22B is "Illegal physical segment number in a
        // page fault", so the number in question is one WE put in a fault message.
        //
        // CONTROL FIRST, then the suspect. Placement #1 is a plain CPU-STAT that must work,
        // so a failure later in the run cannot be blamed on the boot or the swap file.
        // =====================================================================
        [Test]
        [Explicit("~15 min: aborts a program mid-run, then places again, to find the turn.")]
        public void Nd500_AbortedProgramThenPlacement_UnderRealSintran_FindsTheTurn()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // PLACE-DOMAIN loads and STARTS the swapper, so the CPU must be attached before
            // any placement - see the header of the repeated-placement fixture above.
            AttachRealCpuNow();

            // A DEFINE-SWAP-FILE definition does not survive a cold start.
            Step("give-user-space system 8000", 60_000, "@");
            Step("create-file swap-file-0:swap", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("5000", 120_000, "@");
            Step("nd-500", 60_000, "N500:", "@");
            Step("define-swap-file", 60_000, "File name", "FILE NAME", "name", "N500:");
            Step("swap-file-0", 120_000, "N500:");
            Step("exit", 60_000, "@", "N500:");

            // ENTER THE LED FLOPPY. This pack DESCRIPTION-FILE stamps LED-B03 segments with
            // (211160B03-XX-01D:FLOPPY-USER), so without it PLACE-DOMAIN answers "DIRECTORY
            // NOT ENTERED" and there is no running program to abort.
            Step("enter-dir 211160B03,f-d-1,1", 120_000, "@", ":", "?");
            Step("list-directories-entered,,terminal", 60_000, "@");

            int firstFailure = -1;
            int step = 0;

            // ---- THE CONTROL: one clean placement that MUST work. ----
            step++;
            if (!PlaceCpuStatAndReport(step, ref firstFailure))
                Assert.Fail("the CONTROL placement failed - the boot or the swap file is wrong, "
                            + "so nothing later in this run means anything");

            // ---- THE SUSPECT: start an interactive program and ABORT it with ESC. ----
            // LED-B03 is the one interactive domain this pack registers, and it is the one
            // Ronny actually aborted. Three cycles, because one abort may not be enough.
            const int Aborts = 3;
            int abortsThatBrokeMidMonitorCall = 0;   // NOT "started LED" - see the note at the assert
            int abortsWhereLedSpoke = 0;
            for (int a = 1; a <= Aborts; a++)
            {
                int atLed = ConsoleLength();
                Flush($"=====[ abort cycle #{a}: start led-b03, then ESC ]=====");
                Type("nd led-b03");

                // Wait for the program to be genuinely RUNNING before breaking it - aborting
                // before it starts would test nothing. "LED:" is its own prompt; the fallback
                // markers catch the case where it never gets that far, and the transcript
                // then says so rather than the test silently passing.
                int hit = RunUntilAny(atLed, 180_000, "LED:", "Illegal physical segment", "@");
                string started = ConsoleText().Substring(System.Math.Max(0, atLed));
                Flush(started.TrimEnd());
                // DO NOT KEY THIS ON "LED:". LED-B03 does not print that - with no terminal
                // type set it prints its type MENU and asks "What is your terminal type?", and
                // with one set it paints a screen with escape sequences. Waiting for a prompt
                // guessed rather than read off the program is a mistake already recorded once;
                // it made this fixture time out on a program that was running perfectly well.
                bool ledStarted = started.Contains("What is your terminal type")
                                  || started.Contains("Available terminal types")
                                  || started.Contains("");
                Flush($"[ABORT {a}] marker index = {hit} ledProducedOutput={ledStarted}");

                // THE ABORT. This is what the live session did and the clean loop never does.
                int atEsc = ConsoleLength();
                _machine.SerialDataOutput(ESC);
                RunUntilAny(atEsc, 120_000, "@");
                string afterEsc = ConsoleText().Substring(System.Math.Max(0, atEsc));
                Flush(afterEsc.TrimEnd());
                // THE ABORT IS REAL ONLY IF THE MACHINE SAYS SO. "*** N500 USER BREAK WHEN
                // EXECUTING MONITOR CALL AT: ... ***" is the ND-500 being stopped mid-monitor-
                // call - exactly the state Ronny hit live - so that line, and not a prompt we
                // hoped for, is the evidence that the condition under test was produced.
                bool userBreak = afterEsc.Contains("USER BREAK");
                if (userBreak) abortsThatBrokeMidMonitorCall++;
                if (ledStarted) abortsWhereLedSpoke++;
                Flush($"[ABORT {a}] userBreakSeen={userBreak}");
                ReportServicer($"AFTER-ABORT {a}");

                // Does the machine still work RIGHT AFTER the abort?
                step++;
                PlaceCpuStatAndReport(step, ref firstFailure);
            }

            // ---- Keep placing. On the live machine the failure, once it arrived, was
            // permanent - every later placement failed too. Five more says whether that
            // permanence reproduces, or whether this run simply never turned.
            for (int i = 0; i < 5; i++)
            {
                step++;
                PlaceCpuStatAndReport(step, ref firstFailure);
            }

            string verdict = firstFailure < 0 ? "none" : firstFailure.ToString();
            if (_placementsThatNeverRan > 0)
                Flush($"[RESULT] WARNING: {_placementsThatNeverRan} placement(s) never ran at all - "
                      + "a 'first failing placement = none' below is about the ones that DID run.");
            Flush($"[RESULT] first failing placement = {verdict} (of {step}, with {Aborts} aborts)");

            // THE EXPERIMENT MUST HAVE RUN. A "no failure" result is worthless if LED never
            // started, because then nothing was ever aborted and the ESC went to an idle "@".
            // MEASURED 2026-08-31: that is precisely what happened, three cycles in a row, and
            // the fixture still reported first-failing-placement = none. Assert it, so the only
            // way to get a negative result is to have genuinely produced the condition.
            // WHAT THIS ASSERT DOES AND DOES NOT PROVE - corrected 2026-09-01.
            // It counts USER BREAKs, and a USER BREAK only proves the ESC reached the ND-500
            // while a monitor call was outstanding. It does NOT prove LED was doing anything.
            // A program parked on MON 1B waiting for the terminal is inside a monitor call too,
            // so it breaks exactly the same way while having printed nothing. The counter used
            // to be called abortsThatStartedLed and this message used to say the run "did not
            // test aborting a running program at all", which read as though a pass meant a
            // RUNNING program had been aborted. It never meant that.
            //
            // MEASURED, same run, 2026-09-01: the sibling fixture
            // Nd500_AbortedProgramAfterFileSegment_...FindsTheTurn checks the stronger thing -
            // did LED actually PAINT - and got 0 of 3 while this fixture got 3 of 3 breaks. So
            // the two numbers genuinely measure different claims, and only the stronger one
            // says the program was live when it was killed.
            Assert.That(abortsThatBrokeMidMonitorCall, Is.EqualTo(Aborts),
                $"only {abortsThatBrokeMidMonitorCall} of {Aborts} abort cycles produced a USER BREAK, "
                + "so the ESC never reached the ND-500 mid-monitor-call. Check that the LED floppy is "
                + "attached for this test name and that 211160B03 was entered on unit 1.");

            // Reported, deliberately NOT asserted: this fixture aborts LED at its terminal-type
            // menu on purpose - that is the state it exists to test. The number is here so a
            // reader can see which condition was produced rather than infer it from the pass.
            Flush($"[RESULT] cycles where LED produced output = {abortsWhereLedSpoke} of {Aborts}; "
                  + $"cycles that broke mid-monitor-call = {abortsThatBrokeMidMonitorCall} of {Aborts}");
            DumpConsole("aborted-program-placement");

            // Observational on purpose, exactly like the control fixture: the deliverable is
            // the transcript plus the counters either side of each abort. It becomes an
            // assertion once the cause is known, so a fix cannot regress in silence.
            Assert.Pass($"captured: first failing placement = {verdict} of {step}");
        }

        // =====================================================================
        // ABORT A LED THAT IS ACTUALLY PAINTING - the untried variable in C1.
        //
        // WHY A SECOND ABORT FIXTURE. Nd500_AbortedProgramThenPlacement_...FindsTheTurn
        // aborts LED-B03 while it sits at its TERMINAL TYPE MENU, with no type set and no
        // file connected. It measured 9/9 clean. That is a real measurement, but it is a
        // measurement about the WRONG STATE: at the type menu LED has not yet connected its
        // file-as-segment and has not reached into segment 2, so nothing that could leave a
        // stale mapping behind has happened yet. The live session that DID break had a
        // terminal type set and LED painting a screen.
        //
        // So this fixture reproduces the LIVE conditions before the abort:
        //   SET-TERMINAL-TYPE 93   - the type Ronny uses, measured ACCEPTED on this pack
        //   OPEN-FILE ...,100,WX   - the file-as-segment the "F" attribute needs (MON 412B)
        //   wait for the TDV SCREEN INIT - proof LED got past the menu and is really running
        //   THEN ESC
        //
        // The difference between this fixture and its sibling is exactly one thing: what
        // state LED is in when it is killed. If this one turns and the sibling does not,
        // that names the ingredient. If NEITHER turns, the abort is not the cause at all and
        // C1 needs a different lead - which is also a result, and a cheaper one than
        // re-running the sibling a fourth time.
        //
        // ONE RUN IS A SAMPLE. A clean result here is NOT "aborting is safe" - it is one
        // run. The transcript is the deliverable; the assertion below only guarantees the
        // experiment genuinely happened.
        // =====================================================================
        [Test]
        [Explicit("~20 min: aborts LED while it is painting a screen, then places again.")]
        public void Nd500_AbortedProgramAfterFileSegment_UnderRealSintran_FindsTheTurn()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // PLACE-DOMAIN loads and STARTS the swapper, so the CPU must be attached first.
            AttachRealCpuNow();

            // A DEFINE-SWAP-FILE definition does not survive a cold start.
            Step("give-user-space system 8000", 60_000, "@");
            Step("create-file swap-file-0:swap", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("5000", 120_000, "@");

            // ENTER THE LED FLOPPY, and set the terminal type, BOTH at "@" and BOTH before
            // @ND-500. SET-TERMINAL-TYPE is a SINTRAN command: issuing it at "N500:" reaches
            // the wrong interpreter, and answering LED's own "Terminal type" prompt instead
            // does not work because that prompt is the fallback reached only after MGTTY has
            // already answered nothing.
            Step("enter-dir 211160B03,f-d-1,1", 120_000, "@", ":", "?");
            Step("list-directories-entered,,terminal", 60_000, "@");
            Step("set-t-t,,93", 60_000, "@");

            // The file the "F" data segment is assigned to at execution time. 20 pages given
            // EXPLICITLY - CREATE-FILE prompts for the count when it is omitted, and a
            // prompting SINTRAN command eats the NEXT scripted line as its answer.
            // (SCRATCH), not (SYSTEM): SYSTEM's quota on the L packs is exactly full.
            Step("create-file (scratch)ledwork:data,20", 60_000, "NUMBER OF PAGES", "PAGES", "@");

            Step("set-avail", 60_000, "@");
            Step("nd-500", 60_000, "N500:", "@");
            Step("define-swap-file", 60_000, "File name", "FILE NAME", "name", "N500:");
            Step("swap-file-0", 120_000, "N500:");
            Step("exit", 60_000, "@", "N500:");

            int firstFailure = -1;
            int step = 0;

            // ---- THE CONTROL: one clean placement that MUST work. ----
            step++;
            if (!PlaceCpuStatAndReport(step, ref firstFailure))
                Assert.Fail("the CONTROL placement failed - the boot or the swap file is wrong, "
                            + "so nothing later in this run means anything");

            // ---- THE SUSPECT: run LED to a PAINTING screen, then abort it. ----
            const int Aborts = 3;
            int abortsAfterPainting = 0;
            for (int a = 1; a <= Aborts; a++)
            {
                Flush($"=====[ abort cycle #{a}: led-b03 WITH type 93 + open file, then logged out from terminal 2 ]=====");

                // Enter the monitor and do the operator steps INSIDE it. OPEN-FILE has to be
                // at "N500:" and has to precede RUN - the program does not open that file,
                // the operator does. The file TYPE is mandatory: "(SCRATCH)LEDWORK,100,WX"
                // answers NO SUCH FILE NAME even though OPEN-FILE is documented as
                // defaulting to :DATA.
                Step("nd-500", 60_000, "N500:", "@");
                Step("open-file (scratch)ledwork:data,100,wx", 60_000, "N500:");
                // Prints what is actually connected, so a REJECTED open cannot be mistaken
                // for a successful one further down the transcript.
                Step("list-open-files", 60_000, "N500:");
                Step("place-domain led-b03", 120_000, "N500:");

                int atRun = ConsoleLength();
                Type("run");

                // Wait for the TDV screen init, NOT for a guessed prompt. LED-B03 does not
                // print "LED:" on the way in; with type 93 it paints, and the recorded
                // signature is ESC Q then ESC[30;7;80l / ESC[62;62h then the ESC P L10..L40
                // key labels. Waiting on a prompt that was guessed rather than read off the
                // program is a mistake already made once in this file.
                //
                // ── AND IT MUST PROD, OR IT DEADLOCKS WITH THE PROGRAM ───────────────────
                // MEASURED 2026-09-01, first run of this fixture: a bare wait here saw NOTHING
                // for the full 180s in all three cycles, and the ESC then broke LED *inside a
                // monitor call* at 1 644763B. LED had parked on MON 1B (InByte) waiting for the
                // terminal, and a program blocked on a read prints nothing - so the fixture was
                // waiting for output the program would not release until someone typed, and the
                // fixture typed nothing. That is the same instrument-vs-subject deadlock this
                // file already documents for RunDomainUnderRealSintran, and it invalidated three
                // verdicts there before it was understood. Reintroducing it here cost a 15-minute
                // run that measured only my own wait.
                //
                // The prod is CONDITIONAL on the machine's own state, never on a wall clock:
                // only when the CPU is parked AND its last monitor call was a read. Blindly
                // sending a CR would inject a keystroke into whatever prompt a legitimately BUSY
                // program reaches later. A bare CR is an ANSWER, not a neutral nudge - but LED
                // has its terminal type already, so the question it is asking here is its own
                // first prompt and a CR is the right reply to it.
                int runIdx = RunUntilAnyInstrumented(atRun, 240_000,
                                 "[30;7;80l", "[62;62h", "Illegal physical segment");
                for (int prod = 0; runIdx < 0 && prod < 3 && IsParkedOnInput(); prod++)
                {
                    Flush($"[ABORT {a}] parked on a terminal read (MON 1B) - prod #{prod + 1} "
                          + "sending a bare CR; this is LED waiting for US, not a stall");
                    Type("");
                    runIdx = RunUntilAnyInstrumented(ConsoleLength(), 120_000,
                                 "[30;7;80l", "[62;62h", "Illegal physical segment");
                }
                Flush($"[ABORT {a}] post-run marker index = {runIdx}");
                RunFor(3000);   // let it finish painting rather than breaking mid-sequence

                // Parity FIRST. The ND-100 console carries EVEN parity, so a plain
                // Contains("ESC[") finds nothing and the check silently never matches.
                string runRaw = ConsoleText().Substring(System.Math.Max(0, atRun));
                char[] rf = runRaw.ToCharArray();
                for (int i = 0; i < rf.Length; i++) rf[i] = (char)(rf[i] & 0x7F);
                string ran = new string(rf);
                Flush(ran.TrimEnd());

                bool painting = ran.Contains("\u001bQ") || ran.Contains("[30;7;80l") || ran.Contains("PL10");
                bool stuckAtMenu = ran.Contains("What is your terminal type")
                                   || ran.Contains("This terminal type is unknown");
                Flush($"[ABORT {a}] painting={painting} stuckAtMenu={stuckAtMenu}");

                // THE ABORT, at the moment the screen is live.
                // Not with the escape key: LED-B03 contains four calls of monitor call 405B
                // (SwitchUserBreak), which makes the escape key start a routine of LED's own. Measured
                // 2026-12-29: 120 seconds after the key LED still stood at its "LED:" prompt. So the
                // system supervisor stops the process from another terminal, with LOGOUT-PROCESS
                // (ND-60.136.04A, 8.10.8.2: the process is aborted and its user has to leave the monitor).
                bool aborted = LogoutProcessFromSecondTerminal($"ABORT {a}", 1);
                if (painting && aborted) abortsAfterPainting++;
                Flush($"[ABORT {a}] processGone={aborted} countedAsRealAbort={painting && aborted}");
                ReportServicer($"AFTER-PAINTING-ABORT {a}");

                // Make sure we are back at "@" before the next placement, whichever prompt
                // the break left us on.
                int atBack = ConsoleLength();
                Type("");
                int prompt = RunUntilAny(atBack, 60_000, "N500:", "@");
                Flush($"[ABORT {a}] first terminal after the abort: "
                      + ConsoleText().Substring(System.Math.Max(0, atBack)).TrimEnd());
                if (prompt == 0)
                {
                    atBack = ConsoleLength();
                    Type("exit");
                    RunUntilAny(atBack, 60_000, "@");
                }

                step++;
                PlaceCpuStatAndReport(step, ref firstFailure);
            }

            // Live, the failure was PERMANENT once it arrived. Five more placements say
            // whether that permanence reproduces or whether this run never turned.
            for (int i = 0; i < 5; i++)
            {
                step++;
                PlaceCpuStatAndReport(step, ref firstFailure);
            }

            string verdict = firstFailure < 0 ? "none" : firstFailure.ToString();
            if (_placementsThatNeverRan > 0)
                Flush($"[RESULT] WARNING: {_placementsThatNeverRan} placement(s) never ran at all - "
                      + "a 'first failing placement = none' below is about the ones that DID run.");
            Flush($"[RESULT] first failing placement = {verdict} (of {step}, {abortsAfterPainting}/{Aborts} real aborts)");
            DumpConsole("aborted-painting-led-placement");

            // THE EXPERIMENT MUST HAVE RUN. A "no failure" result is worth nothing if LED
            // never painted - then the ESC hit a program still at its menu and this fixture
            // is just a slower copy of its sibling. That exact thing happened to the sibling
            // three cycles in a row on 2026-08-31 while it still reported "none", so the
            // negative result is gated on having produced the condition.
            Assert.That(abortsAfterPainting, Is.EqualTo(Aborts),
                $"only {abortsAfterPainting} of {Aborts} cycles aborted a PAINTING LED, so this run "
                + "did not test the untried variable. Check that the LED floppy is attached for this "
                + "test name, that 211160B03 was entered on unit 1, that SET-T-T 93 was accepted, and "
                + "that OPEN-FILE connected (SCRATCH)LEDWORK:DATA to 100B.");

            // Observational on purpose, like both sibling fixtures: the deliverable is the
            // transcript plus the counters either side of each abort.
            Assert.Pass($"captured: first failing placement = {verdict} of {step}");
        }

        /// <summary>
        /// True when the second terminal is logged in as SYSTEM.
        /// </summary>
        private bool _secondTerminalLoggedIn;

        /// <summary>
        /// Stops the ND-500 process of a terminal from the second terminal, as the system supervisor does.
        /// </summary>
        /// <param name="tag">
        /// Text in front of each line of the report.
        /// </param>
        /// <param name="terminal">
        /// The number of the terminal whose process is to stop.
        /// </param>
        /// <returns>
        /// True when the process was in SINTRAN's own process list before the command and not after it.
        /// </returns>
        private bool LogoutProcessFromSecondTerminal(string tag, int terminal)
        {
            var cm = _machine.ConnectionManager;
            Assert.That(cm.SwitchConsole(1), Is.True, "the second terminal must exist");
            try
            {
                if (!_secondTerminalLoggedIn)
                {
                    int at = ConsoleLength();
                    cm.SendKeyToActiveConsole(ESC);
                    Assert.That(RunUntilAny(at, 60_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "second terminal: login prompt");
                    SecondTerminal(tag, "system", 60_000, "PASSWORD");
                    SecondTerminal(tag, "", 60_000, "@");
                    _secondTerminalLoggedIn = true;
                }

                SecondTerminal(tag, "nd-500", 120_000, "N500:");
                int process = ProcessOfTerminal(SecondTerminal(tag, "process-status", 60_000, "N500:"), terminal);
                Flush($"[{tag}] process of terminal {terminal} before the abort: {process}");
                bool gone = false;
                if (process >= 0)
                {
                    SecondTerminal(tag, $"logout-process {process}", 120_000, "N500:");
                    gone = ProcessOfTerminal(SecondTerminal(tag, "process-status", 60_000, "N500:"), terminal) < 0;
                }
                SecondTerminal(tag, "exit", 60_000, "@");
                return gone;
            }
            finally
            {
                cm.SwitchConsole(0);
            }
        }

        /// <summary>
        /// Types a line at the terminal that is switched on and waits for its answer.
        /// </summary>
        /// <param name="tag">
        /// Text in front of each line of the report.
        /// </param>
        /// <param name="line">
        /// What to type; the return key follows.
        /// </param>
        /// <param name="timeoutMs">
        /// How long to wait, in milliseconds.
        /// </param>
        /// <param name="until">
        /// The prompt that ends the answer. The test fails when it does not come.
        /// </param>
        /// <returns>
        /// The answer, without the parity bits.
        /// </returns>
        private string SecondTerminal(string tag, string line, int timeoutMs, string until)
        {
            var cm = _machine.ConnectionManager;
            int at = ConsoleLength();
            for (int i = 0; i < line.Length; i++) cm.SendKeyToActiveConsole(line[i]);
            cm.SendKeyToActiveConsole('\r');
            int hit = RunUntilAny(at, timeoutMs, until);
            char[] answer = ConsoleText().Substring(at).ToCharArray();
            for (int i = 0; i < answer.Length; i++) answer[i] = (char)(answer[i] & 0x7F);
            string text = new string(answer);
            Flush($"[{tag}] second terminal, '{line}':\n{text.TrimEnd()}");
            Assert.That(hit, Is.GreaterThanOrEqualTo(0), $"second terminal: '{line}' must end at '{until}'");
            return text;
        }

        /// <summary>
        /// Finds the process of a terminal in the answer to PROCESS-STATUS.
        /// </summary>
        /// <param name="list">
        /// The answer: one row for each process, which begins with the process number and the terminal number.
        /// </param>
        /// <param name="terminal">
        /// The terminal number to look for.
        /// </param>
        /// <returns>
        /// The process number, or -1 when the terminal has none.
        /// </returns>
        private static int ProcessOfTerminal(string list, int terminal)
        {
            string[] rows = list.Split('\n');
            for (int i = 0; i < rows.Length; i++)
            {
                string[] words = rows[i].Split(new[] { ' ', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 2 && int.TryParse(words[0], out int process)
                    && int.TryParse(words[1], out int number) && number == terminal)
                    return process;
            }
            return -1;
        }

        // =====================================================================
        // REPEATEDLY PLACE AND RUN *LED*, NOT CPU-STAT - the re-grounded C1 experiment.
        //
        // WHY THIS EXISTS, and why the three earlier C1 runs may have tested the wrong thing.
        // The abort hypothesis those runs were built on turned out to be fabricated: PLAN.md
        // attributed a quote and an ESC-abort to Ronny that he never said and never did
        // ("i did nothing" / "never happened / not me", asked directly 2026-09-01). What he
        // DOES say, verbatim and offered as a hazy recollection rather than a report, is:
        //
        //     "i think i saw it during load of ped, but i dont remmemer"
        //
        // `ped` is a typo for `led` - there is no PED on the pack, only LED-B03, LED-NEW and
        // LED-FORTRAN-A01. So the only thing actually sourced about `Illegal physical segment`
        // is that it happened around LOADING LED.
        //
        // All 28 placements in the three earlier runs were `nd cpu-stat`, chosen because it is
        // small and quick. LED is a far heavier placement: its own program and data segments, a
        // file-as-segment connected to 100B, a terminal type, and a full-screen session. If
        // placement is what turns the machine, CPU-STAT may simply be too small to turn it.
        //
        // NOTHING IS ABORTED HERE. No ESC, no USER BREAK. Each cycle is a clean place-run-exit,
        // because a clean cycle is the only part of the story with a witness.
        //
        // THE NUMBERS NOBODY SOURCED: "about the fourth placement", "every program in every
        // session", "until SINTRAN restarts", "STOP-ND-500 does not clear it". None of those
        // came from Ronny. This fixture therefore asserts NOTHING about when a failure should
        // arrive - it runs a fixed number of cycles and reports what happened.
        // =====================================================================
        /// <summary>
        /// CAPTURE the fault detail when LED-B03 RUN fails "Illegal physical segment" on the
        /// FORWARDED lane (real SINTRAN, real ND-100&lt;-&gt;ND-500 messages, NO emulated MON).
        ///
        /// LED-FORTRAN / LED-B03 run PERFECTLY under nd500x (WSL, ~/run_500.sh, EMULATED MON
        /// calls). So a failure here on the forwarded lane is a MESSAGE / plumbing-emulation bug
        /// (the ND-100&lt;-&gt;ND-500 message, register or descriptor updates), not the program.
        ///
        /// Ronny 2026-09-15: place-domain SUCCEEDS; it is RUN that fails. Run this on both 500
        /// lanes and diff:
        ///   - MACROCODE (functional CpuND500): default, no env.
        ///   - MICROCODE (CpuND500UC): set RETROCORE_ND500_MICROWORD_CS=cont-store-10611.data.
        /// The ND-5000 lane is captured separately by the ND-5000 session AFTER this validates.
        ///
        /// The fault detail (psn / cap / segment / isInstruction / address) is printed by CpuND500
        /// as [FAULT-ENCODING] / TriggerPageFault and reaches TestContext.Out regardless of log
        /// level; the ND-500 instruction trace file (functional lane) shows WHERE in LED-B03 it
        /// faults; ReportServicer + MonTraceReport give the message census to diff lane-vs-lane.
        /// Name carries "UnderRealSintran" (mounts the DOMS pack that registers LED-B03) AND
        /// "LedB03" (attaches the 211160B03 floppy with LED-B03's :PSEG/:DSEG).
        /// </summary>
        [Test]
        [Explicit("Boots real SINTRAN, enters the LED floppy, place+run LED-B03 ONCE, captures the ND-500 illegal-physical-segment fault detail. Run macrocode (default) and microcode (RETROCORE_ND500_MICROWORD_CS) and diff against nd500x-emulated-MON which works.")]
        public void Nd500_LedB03_IllegalPhysSeg_UnderRealSintran_CaptureTraces()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            AttachRealCpuNow();

            // Same setup as Nd500_RepeatedLedPlacement (documented there): swap file, enter the
            // LED floppy on FLOPPY-DISC-1 unit 1, TDV terminal type, the file-as-segment scratch.
            Step("give-user-space system 8000", 60_000, "@");
            Step("create-file swap-file-0:swap", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("5000", 120_000, "@");
            Step("enter-dir 211160B03,f-d-1,1", 120_000, "@", ":", "?");
            Step("list-directories-entered,,terminal", 60_000, "@");
            Step("set-t-t,,93", 60_000, "@");
            Step("create-file (scratch)ledwork:data,20", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("set-avail", 60_000, "@");

            Step("nd-500", 60_000, "N500:", "@");
            Step("define-swap-file", 60_000, "File name", "FILE NAME", "name", "N500:");
            Step("swap-file-0", 120_000, "N500:");
            Step("exit", 60_000, "@", "N500:");

            // PLACE (succeeds) then RUN (fails "Illegal physical segment" - the thing we capture).
            Step("nd-500", 60_000, "N500:", "@");
            Step("open-file (scratch)ledwork:data,100,wx", 60_000, "N500:");
            int atPlace = ConsoleLength();
            Step("place-domain led-b03", 120_000, "N500:");
            string placeTail = ConsoleText().Substring(System.Math.Max(0, atPlace));
            bool placed = !placeTail.Contains("FREE SEGMENT NOT FOUND") && !placeTail.Contains("NOT ENTERED");
            Flush($"[LED-B03] place-domain placed={placed}");

            // ARM the ND-500 instruction trace across the RUN (functional lane; the microword lane
            // still prints the fault detail via [FAULT-ENCODING] to the test output).
            string nd500TracePath = "";
            if (_nd500cpu != null)
            {
                _nd500cpu.InstructionTraceDepth = 512;
                nd500TracePath = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, "ledb03-nd500-run-trace.txt");
                try { if (System.IO.File.Exists(nd500TracePath)) System.IO.File.Delete(nd500TracePath); } catch { }
                try { _nd500cpu.EnableTraceFile(nd500TracePath); _nd500cpu.Tracer = _nd500cpu.CreateDisassemblyTracer(); _nd500cpu.TracingEnabled = true; Flush($"[LED-B03] ND-500 run trace armed -> {nd500TracePath}"); }
                catch (System.Exception ex) { Flush($"[LED-B03] trace arm failed: {ex.Message}"); }
            }
            // Raise the log level so the MMU fault detail (Logger.Log) reaches the test output.
            Logger.SetLogLevel(Logger.LogLevel.Debug);

            int atRun = ConsoleLength();
            Type("run");
            int idx = RunUntilAnyInstrumented(atRun, 240_000, "[30;7;80l", "[62;62h", "Illegal physical segment");
            for (int prod = 0; idx < 0 && prod < 3 && IsParkedOnInput(); prod++)
            {
                Flush($"[LED-B03] parked on a terminal read (MON 1B) - prod #{prod + 1}, bare CR");
                Type("");
                idx = RunUntilAnyInstrumented(ConsoleLength(), 120_000, "[30;7;80l", "[62;62h", "Illegal physical segment");
            }
            RunFor(2000);

            if (_nd500cpu != null) { try { _nd500cpu.DisableTraceFile(); } catch { } }
            Logger.SetLogLevel(Logger.LogLevel.Error);

            // Parity FIRST - the console carries EVEN parity, so a raw Contains finds nothing.
            string raw = ConsoleText().Substring(System.Math.Max(0, atRun));
            char[] fx = raw.ToCharArray();
            for (int i = 0; i < fx.Length; i++) fx[i] = (char)(fx[i] & 0x7F);
            string seen = new string(fx);
            bool illegal = seen.Contains("Illegal physical segment");
            bool painted = seen.Contains("[30;7;80l") || seen.Contains("PL10") || seen.Contains("Q");

            Flush($"[RESULT LED-B03] placed={placed} painted={painted} illegalPhysicalSegment={illegal} markerIdx={idx}"
                  + (nd500TracePath.Length > 0 ? $"  nd500Trace={nd500TracePath}" : ""));
            ReportServicer("LED-B03 RUN");
            try { Flush("[MONTRACE]\n" + _nd500cpu?.MonTraceReport()); } catch { }
            DumpConsole("ledb03-illegal-phys-seg");

            // The fault detail + traces in the transcript ARE the deliverable. Assert the experiment
            // actually happened (place succeeded) so a clean result cannot come from LED never placing.
            Assert.That(placed, Is.True, "place-domain did not place LED-B03 - check the floppy is entered and set-t-t 93 accepted");
            Assert.Pass($"captured LED-B03 run on the forwarded lane: illegalPhysicalSegment={illegal} painted={painted}");
        }

        [Test]
        [Explicit("~25 min: places and runs LED-B03 repeatedly, cleanly, watching for Illegal physical segment.")]
        public void Nd500_RepeatedLedPlacement_UnderRealSintran_FindsTheTurn()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            AttachRealCpuNow();

            Step("give-user-space system 8000", 60_000, "@");
            Step("create-file swap-file-0:swap", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("5000", 120_000, "@");

            // The LED floppy, the terminal type and the file-as-segment file - all at "@" and all
            // before @ND-500, for the reasons documented on the LED fixtures.
            Step("enter-dir 211160B03,f-d-1,1", 120_000, "@", ":", "?");
            Step("list-directories-entered,,terminal", 60_000, "@");
            Step("set-t-t,,93", 60_000, "@");
            Step("create-file (scratch)ledwork:data,20", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("set-avail", 60_000, "@");

            Step("nd-500", 60_000, "N500:", "@");
            Step("define-swap-file", 60_000, "File name", "FILE NAME", "name", "N500:");
            Step("swap-file-0", 120_000, "N500:");
            Step("exit", 60_000, "@", "N500:");

            const int Cycles = 8;
            int firstIllegal = -1;
            int cyclesThatPainted = 0;
            int cyclesThatPlaced = 0;

            for (int c = 1; c <= Cycles; c++)
            {
                int at = ConsoleLength();
                Flush($"=====[ LED cycle #{c} of {Cycles}: place + run + exit, no abort ]=====");

                Step("nd-500", 60_000, "N500:", "@");

                // On cycle 2+ this may answer "ALREADY OPEN" or similar. That is fine and is
                // logged rather than asserted - the point of the cycle is the PLACEMENT.
                Step("open-file (scratch)ledwork:data,100,wx", 60_000, "N500:");
                Step("place-domain led-b03", 120_000, "N500:");

                string placeTail = ConsoleText().Substring(System.Math.Max(0, at));
                bool placed = !placeTail.Contains("FREE SEGMENT NOT FOUND")
                              && !placeTail.Contains("NOT ENTERED");
                if (placed) cyclesThatPlaced++;

                int atRun = ConsoleLength();
                Type("run");

                // PROD ON THE MACHINE'S STATE. LED parks on MON 1B before painting anything -
                // measured 12 times across the D3 census - so a bare wait sees nothing and times
                // out on a program that is running perfectly.
                int idx = RunUntilAnyInstrumented(atRun, 240_000,
                              "[30;7;80l", "[62;62h", "Illegal physical segment");
                for (int prod = 0; idx < 0 && prod < 3 && IsParkedOnInput(); prod++)
                {
                    Flush($"[LED {c}] parked on a terminal read (MON 1B) - prod #{prod + 1}, bare CR");
                    Type("");
                    idx = RunUntilAnyInstrumented(ConsoleLength(), 120_000,
                              "[30;7;80l", "[62;62h", "Illegal physical segment");
                }
                RunFor(2000);

                // Parity FIRST - the console carries EVEN parity and a raw Contains finds nothing.
                string raw = ConsoleText().Substring(System.Math.Max(0, atRun));
                char[] f = raw.ToCharArray();
                for (int i = 0; i < f.Length; i++) f[i] = (char)(f[i] & 0x7F);
                string seen = new string(f);

                bool painted = seen.Contains("[30;7;80l") || seen.Contains("PL10") || seen.Contains("\u001bQ");
                bool illegal = seen.Contains("Illegal physical segment");
                if (painted) cyclesThatPainted++;
                if (illegal && firstIllegal < 0) firstIllegal = c;

                Flush($"[LED {c}] placed={placed} painted={painted} illegalPhysicalSegment={illegal} markerIdx={idx}");
                ReportServicer($"LED CYCLE {c}");

                // TWO exits, not one. The first leaves the PROGRAM and lands on "N500:"; the
                // second leaves the MONITOR and lands on "@". Sending only one strands the
                // fixture at N500:, where every later SINTRAN command answers
                // "NO SUCH COMMAND OR DOMAIN" - measured 2026-09-01, and it silently turned
                // eight placements into no placements at all.
                Step("exit", 60_000, "N500:", "@");
                int atOut = ConsoleLength();
                Type("exit");
                RunUntilAny(atOut, 60_000, "@");
            }

            string verdict = firstIllegal < 0 ? "none" : firstIllegal.ToString();
            Flush($"[RESULT] first cycle with Illegal physical segment = {verdict} of {Cycles}; "
                  + $"placed={cyclesThatPlaced}/{Cycles} painted={cyclesThatPainted}/{Cycles}");
            DumpConsole("repeated-led-placement");

            // THE EXPERIMENT MUST HAVE HAPPENED. "No failure" is worth nothing if LED never
            // actually ran - that is how the earlier abort fixtures reported nine clean
            // placements while placements 2..9 never executed.
            Assert.That(cyclesThatPainted, Is.EqualTo(Cycles),
                $"only {cyclesThatPainted} of {Cycles} cycles got LED painting, so this run did not "
                + "repeatedly place a working LED and a 'no failure' result means nothing. Check the "
                + "floppy is entered, SET-T-T 93 accepted, and (SCRATCH)LEDWORK:DATA connected to 100B.");

            // Observational: the transcript and the per-cycle counters are the deliverable.
            Assert.Pass($"captured: first illegal-physical-segment cycle = {verdict} of {Cycles}");
        }

        /// <summary>Say whether the PST watch is STILL aimed at the live table.
        ///
        /// The point is not to report PSTP - it is to make an empty trace self-refuting. The
        /// watch is armed once from PSTP and PSTP can move afterwards, so "no writes seen" has
        /// two completely different causes and the trace itself cannot separate them:
        ///   * SINTRAN really never wrote the table, or
        ///   * we have been watching the address the table used to live at.
        /// Arming the thing AND something that must hold if the thing is real is what turns
        /// silence into a contradiction. Borrowed from the ND-5000 session, which caught 30
        /// false hits on an aliased print address by also arming the guard chain that is the
        /// only way to reach it - and getting zero.</summary>
        private void ReportPstWatchCoverage(string tag)
        {
            if (_pstWatchArmedPstp == 0)
            {
                Flush($"[PSTWATCH {tag}] never armed - any 'no PST writes' reading is VOID.");
                return;
            }
            uint now = _nd500cpu?.PSTP ?? 0;
            if (now == _pstWatchArmedPstp)
            {
                Flush($"[PSTWATCH {tag}] still aimed at the live table (PSTP=0x{now:X8} unchanged "
                      + "since arming), so an empty trace really does mean no writes.");
            }
            else
            {
                Flush($"[PSTWATCH {tag}] **STALE** - armed on PSTP=0x{_pstWatchArmedPstp:X8} but PSTP "
                      + $"is now 0x{now:X8}. The window has been watching the address the table USED "
                      + "to be at. Any 'no PST writes' conclusion from this run is VOID, and an empty "
                      + "trace here is evidence about the INSTRUMENT, not about SINTRAN.");
            }
        }

        /// <summary>Place and run CPU-STAT once, report what happened, and say whether it ran.
        /// Shared by the two turn-hunting fixtures so both report in the SAME format - a
        /// difference between their transcripts is then a difference in the MACHINE, not in
        /// how the two tests happen to print.</summary>
        private bool PlaceCpuStatAndReport(int step, ref int firstFailure)
        {
            int at = ConsoleLength();
            Flush($"=====[ placement #{step} ]=====");
            Type("nd cpu-stat");
            RunUntilAny(at, 180_000, "@");
            string tail = ConsoleText().Substring(System.Math.Max(0, at));
            Flush(tail.TrimEnd());

            bool broke = tail.Contains("Illegal physical segment");
            bool ran = tail.Contains("CPU type");

            // A PLACEMENT THAT NEVER RAN IS NOT A CLEAN PLACEMENT - corrected 2026-09-01.
            // firstFailure used to track ONLY `Illegal physical segment`, so a run where every
            // placement answered `NO SUCH COMMAND OR DOMAIN` still reported
            // "first failing placement = none of 9" and read as nine clean placements.
            // MEASURED: that is exactly what the AfterFileSegment rerun did - placement 1 ran and
            // 2..9 did not, because the fixture was sitting at the N500: monitor prompt while
            // typing `nd cpu-stat`, which is a SINTRAN command. Nine failures reported as none.
            //
            // `ran` and `broke` are DIFFERENT questions and both belong in the verdict: "the
            // machine broke the way the live session broke" versus "we never asked it anything".
            if (!ran)
                Flush($"[PLACEMENT {step}] DID NOT RUN - no 'CPU type' in the reply. This placement "
                      + "measured nothing; do not count it as clean. Usual cause: we are at the "
                      + "N500: monitor prompt and `nd cpu-stat` is a SINTRAN command.");
            Flush($"[PLACEMENT {step}] ran={ran} illegalPhysicalSegment={broke}");
            if (broke && firstFailure < 0) firstFailure = step;
            if (!ran) _placementsThatNeverRan++;
            ReportServicer($"PLACEMENT {step}");
            return ran && !broke;
        }

        /// <summary>Our own account of what the servicer did, so the turn can be WATCHED
        /// happening rather than inferred from the console after the fact. If any counter
        /// steps differently across an abort, that is the lead.</summary>
        private void ReportServicer(string label)
        {
            if (_nd500if?.Servicer == null) return;
            var sv = _nd500if.Servicer;
            Flush($"[SERVICER {label}] messages={sv.MessagesProcessed} starts={sv.StartMessagesSeen} "
                  + $"trapsAttempted={sv.TrapStopsAttempted} trapsPosted={sv.TrapStopsPosted} "
                  + $"lastTrapNumber={sv.LastTrapNumber} lastTrapPc=0x{sv.LastTrapPc:X8} "
                  + $"lastTrapAddress=0x{sv.LastTrapAddress:X8}");
            // Every 3WREG/3DEPR SINTRAN sent, with the trap-enable registers 29/33/39 (context
            // offsets 164B/204B/234B) - see Nd500MicrocodeServicer.TrapEnableRegs for why.
            for (int rw = 0; rw < sv.RegisterWriteLog.Count; rw++)
                Flush($"[REGWRITE {label} #{rw}] {sv.RegisterWriteLog[rw]}");

            // THE MIDDLE LINK OF THE MON EXCHANGE - and until now this LANE never printed it.
            // MonitorAnswerPathReport counts all four monitor-answer outcomes (commit 3a8ae5a36)
            // because the answer path could otherwise answer a call, never say WHICH message, and
            // print nothing at all. At the console that is indistinguishable from "the other side
            // never came back", so it points the hunt at SINTRAN when the defect would be ours.
            //
            // IT HAD EXACTLY ONE CALLER IN THE WHOLE REPOSITORY, and it was the OCTOBUS harness
            // (Nd100SintranNd5000OctobusBootHarnessTests.cs). So the plan item "no run has looked
            // at the numbers" was understating it: on the ND-500 lane there was nothing to look
            // at, because nothing asked. Audit instruments PER LANE, not per repository - a
            // caller count of one means the sister lane is blind.
            Flush($"[MON-ANSWER {label}] {sv.MonitorAnswerPathReport()}");

            // THE CLASSIC HALF OF THE STANDOFF-230 A/B. The octobus lane parks the swapper because
            // our MON 377B answer writes parameter 3's value slot (HW 0o104 = 5AP3/5DP3), which IS
            // SWMSG.SWPINFO (HSWPI=0o104) - the pointer SINTRAN parks the pending request in - and
            // it lands between SINTRAN's store and LNEWSWAP's `IF D><0` gate.
            //
            // The layout is NOT the bug: section 3.4 of the message-processing reference verifies
            // both arrays against the raw microwords, and THIS LANE answers 377B into the swapper's
            // own SWMSG 78 times with K=0 and works. So the difference is ORDERING, and the only
            // way to see it is to run the SAME instrument on both lanes and compare. Printing it
            // only on the lane that fails would have been another one-caller instrument - exactly
            // the blindness the MON-ANSWER note above records.
            var mal = sv.MonAnswerLog;
            Flush($"[MON-ANSWER LEDGER {label}] {mal.Count} answered (call, argc, target, node state)");
            for (int mi = 0; mi < mal.Count; mi++) Flush("   " + mal[mi]);

            // Both censuses, octal MICFU, only the codes actually seen. A code present in the
            // first column and absent from the second is a message whose case returned early -
            // real, and invisible to anything that listens to MessageProcessed alone.
            if (_micfuObserved != null && _micfuProcessed != null)
            {
                var seen = new System.Text.StringBuilder();
                int missing = 0;
                for (int m = 0; m < _micfuObserved.Length; m++)
                {
                    if (_micfuObserved[m] == 0 && _micfuProcessed[m] == 0) continue;
                    seen.Append($" {Convert.ToString(m, 8)}B:{_micfuObserved[m]}/{_micfuProcessed[m]}");
                    if (_micfuProcessed[m] < _micfuObserved[m]) missing++;
                }
                Flush($"[MICFU {label}] observed/processed{seen}"
                      + (missing > 0
                         ? $"   <- {missing} micro-function(s) reached fewer subscribers than messages"
                         : "   (every observed message also reached the processed event)"));
            }
        }


        // THE NAME IS LOAD-BEARING - do not "tidy" it. Two substrings in the TEST NAME gate what
        // this fixture gets, and neither is a parameter:
        //   "UnderRealSintran" -> mounts DomainsImagePath (RETROCORE_BIGDISK0L_DOMS). Without it
        //                         the harness mounts ImagePath and IGNORES that env var entirely.
        //   "LinkageLoader"    -> attaches the floppies, NLL on FD0 and LED on FD1.
        // MEASURED 2026-08-31: named without either, this test booted BIGDISK0-L.IMG with NO
        // floppy in any drive, and ENTER-DIRECTORY answered "DEVICE ERROR" - which reads as a
        // device/unit problem and is nothing of the kind. The pack boots perfectly and SINTRAN
        // answers normally, so there is no symptom pointing at the real cause.
        [Test]
        [Explicit("Operator procedure under construction - run by name, reads the console transcript")]
        public void Nd500_LinkageLoader_InstallDomain_UnderRealSintran_VendorProcedure_Capture()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // ATTEMPT 1 (2026-08-31) FAILED IN TWO WAYS AND BOTH ARE RECORDED HERE, because the
            // transcript is the only reason we know either of them:
            //
            //  (a) LIST-DIRECTORIES-ENTERED PROMPTS. It asks "DIRECTORY NAME:" and then
            //      "OUTPUT FILE:". My Step() waited for "@", which never came, timed out silently
            //      after 30 s, and the NEXT scripted line was then typed INTO the prompt - so
            //      "nd-500" became a directory name and "list-domain ,," became an output file.
            //      Everything after that ran on the SINTRAN command line and never reached the
            //      ND-500 monitor. This is a documented trap in this project ("a prompting command
            //      eats the next scripted line") and I walked into it anyway. EVERY prompt must be
            //      named in the expect-list and answered by its own Step.
            //
            //  (b) ENTER-DIRECTORY with FLOPPY-DISC-1 / unit 1 answered
            //      "DEVICE ERROR (DEVICE-FUNCTION READ-LAST-STATUS TO GET STATUS)", and a later
            //      command confirmed "DIRECTORY NOT ENTERED". So the device name / unit pair for
            //      the LED floppy is NOT known - it was my guess from the fact that this fixture
            //      attaches NLL on FD0 and LED on FD1.
            //
            // So this run is a PROBE, not the install. It asks the machine which device/unit
            // actually carries a floppy, by trying both units and listing the result after each.
            // The install sequence goes in only once these answers exist - building it on a
            // guessed device is what produced a 13-minute run that proved nothing.

            // Baseline: what is entered before we start. Both prompts answered explicitly;
            // an empty answer to OUTPUT FILE means "list to the terminal".
            Step("list-directories-entered", 30_000, "DIRECTORY NAME");
            Step("", 30_000, "OUTPUT FILE");
            Step("", 30_000, "@");

            // DEVICE/UNIT SETTLED 2026-08-31, from the machine rather than from a guess:
            //     DIR INDEX 0  : DISC-75MB-1   UNIT 0 : PACK-ONE
            //     DIR INDEX 40 : FLOPPY-DISC-1 UNIT 0 : 210319H02-XX-01D   (NLL)
            //     DIR INDEX 41 : FLOPPY-DISC-1 UNIT 1 : 211160B03-XX-01D   (LED)
            // LIST-FILES on the LED directory then returned all 8 files, matching byte-for-byte
            // what the ndfs library reads from the same image offline. Two independent paths to
            // the same list, so the media is not in question.
            //
            // ENTER-DIRECTORY answers with a BARE "@" on success - it prints nothing at all. The
            // only way to know it worked is to ask afterwards, which is why each is followed by
            // LIST-DIRECTORIES-ENTERED.
            Step("enter-directory", 30_000, "DIRECTORY NAME");
            Step("", 30_000, "DEVICE NAME");
            Step("floppy-disc-1", 30_000, "DEVICE UNIT", "UNIT");
            Step("0", 60_000, "@");
            Step("enter-directory", 30_000, "DIRECTORY NAME");
            Step("", 30_000, "DEVICE NAME");
            Step("floppy-disc-1", 30_000, "DEVICE UNIT", "UNIT");
            Step("1", 60_000, "@");
            Step("list-directories-entered", 30_000, "DIRECTORY NAME");
            Step("", 30_000, "OUTPUT FILE");
            Step("", 30_000, "@");

            // ── Into the loader ──
            // Route to NLL: is the one the placement fixture already proves - PLACE-DOMAIN then
            // RUN. The loader binary lives on the PACK under FLOPPY-USER (copied there earlier),
            // which is why this source needs no directory prefix.

            // ---- CREATE AND DEFINE A SWAP FILE, or PLACE-DOMAIN cannot allocate ----
            // MEASURED 2026-08-31: with the CPU attached, place-domain gets as far as
            //     > Allocating memory - 7116B pages
            //     SWAPPING SPACE NOT AVAILABLE
            // The monitor needs an ND-500 swap file and this pack has none DEFINED.
            //
            // SINTRAN-Commands.md DEFINE-SWAP-FILE says the file "must be a CONTIGUOUS file, and
            // must be created before this command is used", SYSTEM needs at least RW to it, and -
            // the part that makes this a per-run step rather than a pack property -
            // "definition of swap files will survive a warm start, but NOT A COLD START".
            // Our harness cold-starts every run, so the definition must be re-issued every boot
            // even on a pack that already carries the file.
            //
            // Sequence lifted from Nd500SwapFile_CreateAndDefine_Capture in the ND-5000 Octobus
            // harness, which already proves it on a comparable 75MB pack. Its closing comment is
            // exactly our symptom: "If the swap file took effect this gets past Allocating memory
            // instead of SWAPPING SPACE NOT AVAILABLE."
            //
            // DELIBERATE DIFFERENCE: that fixture opens with "set-avail" and this one does not.
            // Our pack is demonstrably available already - this test has listed its directories
            // and resolved domains on it. Noted because it is the one step omitted, so it is the
            // first thing to add back if the allocation still fails.

            // SYSTEM quota has to be raised BEFORE the file is created. This pack has SYSTEM full
            // to the page (21713/21713) with 16419 pages still free on the volume, which is the
            // same exhausted-quota finding as plan item 1B.1a.
            Step("give-user-space system 8000", 60_000, "@");

            // CREATE-FILE prompts "NUMBER OF PAGES:" and a NON-ZERO answer is what makes the file
            // CONTIGUOUS - which a swap file must be. A bare CR here would create a normal indexed
            // file that DEFINE-SWAP-FILE then rejects.
            Step("create-file swap-file-0:swap", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("5000", 120_000, "@");
            // ---- CLEAR THE OLD FILE-COPY LEFTOVERS SO COPY-DOMAIN CAN DO ITS JOB ----
            // MEASURED 2026-08-31: with the loader running, COPY-DOMAIN answered "FILE ALREADY
            // EXISTS" - FILE, not domain. ndfs on the exported pack shows it HAD created
            // (SYSTEM)LINKAGE-LOAD-H02:LINK (0 pages) and then aborted on the pre-existing :PSEG.
            // So the vendor command works; the segments left behind by the original @COPY-FILE
            // install are what stop it finishing, and an empty :LINK is not the fix on its own
            // (tested and refuted 2026-08-26 - registration is the gate, not the file set).
            //
            // Deleted BEFORE place-domain, while nothing holds them open. The pack is mounted
            // in memory, so this cannot touch the source image on disk.
            //
            // :LINK is expected to be ABSENT on a fresh source pack - the delete then just errors
            // and returns to "@", which is harmless and keeps one list for both cases.
            // DELETE-FILE takes the name inline and documents no confirmation prompt, but "CONFIRM"
            // is in the expect-list so a prompting build does not time out and feed the next line
            // into the prompt.
            // REPAIR IS OPT-IN. Without it this fixture only OBSERVES, so the same test can be
            // pointed at an already-repaired pack without destroying what it is meant to check:
            // these deletes would remove exactly the :PSEG/:DSEG/:LINK that COPY-DOMAIN created.
            bool doRepair = Environment.GetEnvironmentVariable("RETROCORE_ND500_REPAIR") == "1";
            Flush($"[repair] destructive install steps {(doRepair ? "ENABLED" : "SKIPPED")} "
                  + "(set RETROCORE_ND500_REPAIR=1 to enable)");

            string[] leftovers = { "PSEG", "DSEG", "UTIL", "LINK" };
            for (int i = 0; doRepair && i < leftovers.Length; i++)
            {
                Step($"delete-file (SYSTEM)LINKAGE-LOAD-H02:{leftovers[i]}", 60_000,
                     "CONFIRM", "confirm", "@");
                Step("yes", 60_000, "@");   // no-op at "@" if nothing asked; answers it if it did
            }
            Step("list-files (SYSTEM)LINKAGE-LOAD-H02", 30_000, "OUTPUT FILE", "@");
            Step("", 30_000, "@");

            Step("list-files (SYSTEM)SWAP-FILE", 30_000, "OUTPUT FILE", "@");
            Step("", 30_000, "@");

            Step("nd-500", 60_000, "N500:", "@");

            // ATTACH THE REAL ND-500 CPU BEFORE PLACE-DOMAIN. MEASURED 2026-08-31, and this
            // fixture crashed three times in a row without it.
            //
            // The harness default is servicer-only for boot + login, and AttachRealCpuNow() is
            // what installs the ProcessHost bridge. Every OTHER fixture calls it just before RUN,
            // because "the real engine is only needed from RUN onward" (see the doc comment on
            // AttachRealCpuNow). That is not true for PLACE-DOMAIN: the monitor LOADS AND STARTS
            // THE SWAPPER as part of placement, so a CPU has to be there to take the start.
            //
            // Without it the failure is silent and looks exactly like an emulator defect:
            //   * the swapper start (MICFU=23B 3START) arrives at the servicer,
            //   * ProcessHost is null, so startTaken stays false,
            //   * the message falls through to the generic answer instead of the
            //     return-false/stay-WAITING path, and is answered IMMEDIATELY with an
            //     all-zero stop record: N5STA=3 STOPR=0 NUMPA=0 MCNO=0 TRAPN=0,
            //   * nd-500-mon reads that as a stopped process with trap number 0. Its trap-name
            //     table starts at ZERO = bit 5 (carved from nd-500-mon-j04 BANK2::22c4), so
            //     there is NO entry for 0-4 and it renders the fall-through text:
            //         ND-500(0) error:  The Swapper stopped
            //          NOT KNOWN TRAP
            //         at program address:  0         0B
            // The "program address 0" is the giveaway - the swapper entry is 0x08000004, so a
            // zero P is a field NOBODY SET, not a value the swapper ever ran to.
            //
            // Both hypotheses this cost time on were refuted by the same capture: the servicer
            // declined NOTHING (116 answers, every one N5STA=0003 "understood"), and no
            // PHYSWR/PHYSRD message was ever sent, so TryResolvePhysicalSegmentAddress and the
            // 5ERANSWER path are not involved at all.
            AttachRealCpuNow();

            // DEFINE-SWAP-FILE prompts for the file name, so the name goes on its OWN line - a
            // prompting SINTRAN command eats the next scripted line if it is answered inline.
            Step("define-swap-file", 60_000, "File name", "FILE NAME", "name", "N500:");
            Step("swap-file-0", 120_000, "N500:");

            // Ask the monitor what it now believes rather than assuming the define took. This
            // prints file-system statistics AND current usage, so a file that was accepted but is
            // unusable still shows up here.
            Step("list-swap-file-info", 60_000, "number", "NUMBER", "N500:");
            Step("0", 60_000, "N500:");

            // ---- PROBE: does THIS pack resolve the loader by PLAIN NAME? ----
            // PLACED HERE ON PURPOSE, and my first attempt got it WRONG. It must come AFTER both
            // of its preconditions:
            //   * AttachRealCpuNow() - PLACE-DOMAIN starts the swapper, so with no CPU the start
            //     is answered with an all-zero stop record and the monitor prints
            //     "NOT KNOWN TRAP at program address: 0  0B", and
            //   * DEFINE-SWAP-FILE - otherwise "SWAPPING SPACE NOT AVAILABLE".
            // Run before either and the probe faithfully reproduces OUR OWN two known defects
            // while looking exactly like a fact about the pack. Measured 2026-08-31: that is
            // precisely what happened, and the "result" was worth nothing. An instrument placed
            // upstream of its own preconditions measures the setup, not the subject.
            //
            // On the ORIGINAL pack this is expected to fail - the loader is not registered there.
            // On a COPY-DOMAIN-repaired pack it is the whole question: the domain entry exists at
            // description-file offset 0x174, but the segment entry at 0x4184 still carries a
            // floppy prefix, and that prefix is not consulted until :PSEG/:DSEG are OPENED.
            //     RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-ALLDOMS-FIXED.IMG
            Step("place-domain LINKAGE-LOAD-H02", 120_000, "N500:");



            // MEASURED 2026-08-31, and the first two attempts here were both wrong:
            //  - "(FLOPPY-USER)LINKAGE-LOAD-H02" points at a user that owns NOTHING on this pack.
            //    The loader files live on SYSTEM: LINKAGE-LOAD-H02:PSEG (61 pages), :DSEG (1067),
            //    :UTIL (2). That path was inherited from a fixture written for a DIFFERENT pack.
            //  - It does not matter anyway, because PLACE-DOMAIN resolves a DOMAIN through the
            //    description file, and LIST-DOMAIN on this pack returns only SCRATCH-DOMAIN and
            //    LED-B03. The loader is not registered at all - which is the same transplanted
            //    description file that causes the original failure.
            //
            // Note also there is NO :LINK file for LINKAGE-LOAD-H02 on this pack, only :PSEG and
            // :DSEG. ND-60.136.04A:1105 says a segment is a :PSEG/:DSEG/:LINK trio, so this is
            // not a complete segment set either.
            //
            // So try the DIRECTORY-PREFIXED form: the NLL floppy is now entered and carries its
            // OWN description file, in which LINKAGE-LOAD-H02 *is* registered. Whether the
            // monitor consults the prefixed directory's description file is exactly the open
            // question, and this is the cheapest way to ask it.
            Step("place-domain (210319H02-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02", 120_000, "N500:");

            // RUN TAKES MINUTES TO REACH "Nll:". MEASURED 2026-08-31: the loader banner did not
            // arrive within 180s, the Step gave up, and the NEXT scripted line went into the
            // loader prompt when it finally appeared - the prompting-command trap in slow-start
            // form. 420s is the measured start plus headroom.
            //
            // "N500:" is deliberately NOT in the expect-list any more. It matches the prompt we
            // are ALREADY sitting on, so a run that does nothing at all returns instantly and
            // looks identical to a successful one.
            // MEASURED 2026-08-31 across three runs: the loader takes OVER SEVEN MINUTES to print
            // its banner, and 420s was still short - the banner arrived during the NEXT step, so
            // every transcript carried a false "[!! did NOT reach NLL:]" beside a loader that had
            // started perfectly well. A timeout that expires on a HEALTHY path is worse than no
            // timeout: it teaches the reader to discount the one line that would announce a real
            // stall. 900s is the measured worst case plus room.
            Step("run", 900_000, "NLL:", "Nll:");

            // WHAT IS REGISTERED, BEFORE WE CHANGE ANYTHING. The pack description file is LED's
            // transplant, so this should show LED-B03 and SCRATCH-DOMAIN and no loader. Recording
            // it makes the after-state a comparison instead of an assertion.
            Step("list-domain", 60_000, "Domain-name", "Domain name", "domain", "NLL:", "Nll:");
            Step("", 60_000, "NLL:", "Nll:", "@");

            // ---- COPY-DOMAIN: THE REPAIR, and the step the original file copy skipped ----
            // COPY-DOMAIN REWRITES THE STORED NAMES as it copies; @COPY-FILE cannot
            // (ND-30.003.007:4607). That is the whole defect: this pack description file was
            // transplanted by file copy, so every stored name still carries the floppy directory
            // prefix, and the prefix is not consulted until :PSEG/:DSEG are OPENED - which is why
            // SET-DOMAIN and LOAD-SEGMENT succeed and only EXIT fails.
            //
            // Source MUST carry (directory:user); destination MUST NOT (ND-60.136.04A:2159) and is
            // QUOTED, because the quotes are what CREATE the domain (ND-30.003.007:4597).
            //
            // Measured 2026-08-31 against LED-B03: this exact shape answered "Domain already
            // exists", which is the correct reply for a registered domain and proves the command
            // path works. LINKAGE-LOAD-H02 is NOT registered, so this is the real repair.
            if (doRepair)
            {
                // RENAME-DEFAULT-DIRECTORY-AND-USER *BEFORE* COPY-DOMAIN. THIS STEP WAS MISSING,
                // and its absence is exactly what the 2026-08-31 clean probe measured:
                //     N500: place-domain LINKAGE-LOAD-H02
                //     > Allocating memory - 7116B pages
                //     ERROR IN PLACE SEGMENT.  SEGMENT NAME:
                //     (211160B03-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02PSEG
                //     NO SUCH FILE NAME
                // The DOMAIN resolved (registration worked), but the SEGMENT entry carried the LED
                // floppy directory - because COPY-DOMAIN writes new entries using the DEFAULT
                // directory/user recorded in the description file, and this pack description file
                // is LED's transplant. Renaming the default first is what makes the copy write a
                // pack-local name.
                //
                // ND-30.003.007:4625 gives the order explicitly - RENAME-DEFAULT-DIRECTORY-AND-USER,
                // THEN COPY-DOMAIN - and ND-60.136.04A 6.9.12 gives the syntax: the new directory
                // and user "unabbreviated ... including parentheses and the colon". An exact match
                // is required, so the pack name PACK-ONE is used, not the drive or the label.
                // NOTE the manual prints the PROMPT as "(New-directory;new-user):" with a
                // semicolon while the VALUE takes a colon - do not copy the semicolon.
                Step("rename-default-directory-and-user", 60_000,
                     "New-directory", "directory", "DIRECTORY", "NLL:", "Nll:");
                Step("(PACK-ONE:SYSTEM)", 120_000, "NLL:", "Nll:");

                Step("copy-domain", 60_000, "Source-domain", "Source", "source", "SOURCE", "NLL:", "Nll:");
                Step("(210319H02-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02", 60_000,
                 "Destination-domain", "Destination", "destination", "DESTINATION", "NLL:", "Nll:");
                Step("\"LINKAGE-LOAD-H02\"", 300_000, "NLL:", "Nll:");
            }

            // Did it land? Same question as before the copy, so the two lists can be diffed.
            Step("list-domain", 60_000, "Domain-name", "Domain name", "domain", "NLL:", "Nll:");
            Step("", 60_000, "NLL:", "Nll:", "@");
            Step("exit", 60_000, "N500:", "@");

            // ── THE SERVICER'S OWN ACCOUNT, which the console cannot give ──
            // Needed for the NOT KNOWN TRAP split: the monitor's trap-name table starts at ZERO =
            // bit 5 (ND-5000 session, carved from nd-500-mon-j04 BANK2::22c4), so there is NO entry
            // for trap numbers 0-4. A rendered "0" is therefore BELOW the first entry and can only
            // come from a field nobody set - which points at our answer message, not at a trap.
            //
            // What to read here:
            //   * "PHYSWR seg=N DECLINED - no PST entry" (or PHYSRD) - the servicer refusing a
            //     message it cannot resolve, which sets understood=false and answers 5ERANSWER.
            //     That is an UNIMPLEMENTED branch, not a broken one.
            //   * the trap count - if the CPU posted NO trap, the number the monitor rendered did
            //     not come from a trap at all.
            //
            // THIS DUMP DID NOT EXIST IN THIS FIXTURE UNTIL 2026-08-31. RunDomainUnderRealSintran
            // has it; this test is standalone and never called that, so the first repeat run could
            // not have answered the question it was launched to answer. An instrument that exists
            // in a SIBLING path is not an instrument you have.
            if (_nd500if?.Servicer != null)
            {
                var sv = _nd500if.Servicer;

                // THE TRAP COUNTERS FIRST, because they answer the question on their own.
                // ATTEMPTED vs POSTED is deliberate: a trap the CPU tried to post and could not
                // is a different finding from one it never raised, and only printing POSTED
                // cannot tell those apart. If BOTH are zero, the "NOT KNOWN TRAP" number the
                // monitor rendered was never produced by a trap, and the search moves entirely
                // onto the answer message.
                Flush($"[SERVICER] trap stops: attempted={sv.TrapStopsAttempted} posted={sv.TrapStopsPosted} "
                      + $"lastTrapNumber={sv.LastTrapNumber} lastTrapPc=0x{sv.LastTrapPc:X8} "
                      + $"lastTrapAddress=0x{sv.LastTrapAddress:X8}");
                Flush($"[SERVICER] messages processed: {sv.MessagesProcessed}, "
                      + $"start messages seen: {sv.StartMessagesSeen}");

                var ml = sv.MessageLog;
                Flush($"[SERVICER] message log ({ml.Count} entries, ring - oldest may be gone):");
                for (int i = 0; i < ml.Count; i++)
                    Flush($"[SERVICER]   {ml[i]}");
            }
            else
            {
                // Say WHY it is empty rather than printing nothing: a missing servicer and a
                // servicer with nothing to say are different findings.
                Flush("[SERVICER] no servicer attached - message log NOT collected");
            }


            // ---- WRITE THE REPAIRED PACK OUT (Ronny, 2026-08-31: "Also write out a repaired pack") ----
            // The mount is in-memory, so without this every install step above dies with the test.
            // ALWAYS a NEW file: the source image is never written to, and ExportPack refuses the
            // destination outright if it resolves to the same path.
            ExportPack(Path.Combine(TestContext.CurrentContext.WorkDirectory, "BIGDISK0-L-ALLDOMS-FIXED.IMG"));

            DumpConsole("install-vendor-procedure");
        }

        /// <summary>
        /// T1.6 route A (Ronny's pick 2026-09-09): REGISTER the staged old-format domain via the
        /// Linkage-Loader so it gets a VALID description-file entry, THEN convert it. Run 2 proved
        /// CONVERT-DOM accepts a raw-copied source then exits silently - the HD00 DESC carries
        /// source-machine file references (System Supervisor p.123 "must be corrected"). COPY-DOMAIN
        /// REWRITES the stored names as it copies (ND-30.003.007:4607) - which is exactly the
        /// correction, the same repair the LINKAGE-LOAD-H02 install fixture above performs.
        ///
        /// KEY STEP the raw copy skips: RENAME-DEFAULT-DIRECTORY-AND-USER BEFORE COPY-DOMAIN, so the
        /// rewritten segment names use a pack-local directory/user, not HD00's. Set default to
        /// (PACK-ONE:SYSTEM) so the destination domain lands under SYSTEM and CONVERT-DOM (run as
        /// SYSTEM) then finds it by bare name. Source carries (dir:user); destination is quoted
        /// (the quotes CREATE it). One boot: reach Nll: -> rename-default -> copy-domain -> exit ->
        /// place+run CONVERT-DOM -> convert. Needs the NLL floppy (name has "LinkageLoader") and the
        /// staged pack: RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-CONVDOM.IMG.
        /// </summary>
        [Test, Explicit("T1.6 register-then-convert; needs NLL floppy + RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-CONVDOM.IMG")]
        public void Nd500_LinkageLoader_RegisterAndConvertWpDummy_UnderRealSintran_Probe()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // Quota + a CONTIGUOUS swap file (the loader's PLACE-DOMAIN needs one, per the install
            // fixture above). Non-zero page count = contiguous.
            Step("give-user-space system 8000", 60_000, "@");
            Step("create-file swap-file-0:swap", 60_000, "NUMBER OF PAGES", "PAGES", "@");
            Step("5000", 120_000, "@");

            // Enter the NLL floppy (unit 0) - the loader is NOT registered on the pack, so it is
            // reached from the floppy's own description file (same as the install fixture).
            Step("enter-directory", 30_000, "DIRECTORY NAME");
            Step("", 30_000, "DEVICE NAME");
            Step("floppy-disc-1", 30_000, "DEVICE UNIT", "UNIT");
            Step("0", 60_000, "@");

            Step("nd-500", 60_000, "N500:", "@");
            AttachRealCpuNow();     // PLACE-DOMAIN starts the swapper, so a CPU must be attached now.
            Step("define-swap-file", 60_000, "File name", "FILE NAME", "name", "N500:");
            Step("swap-file-0", 120_000, "N500:");

            // Place + run the loader from the floppy; it takes minutes to reach Nll:.
            Step("place-domain (210319H02-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02", 120_000, "N500:");
            // WAIT FOR THE BANNER, NOT A BARE "Nll:". MEASURED (register run 1): a bare "Nll:" match let
            // the first command be typed DURING loader startup and lost - the banner "ND-Linkage-Loader"
            // is unambiguous, and a settle buffer after it lands us at the real command prompt.
            // MEASURED (register v5): the loader PARKS ON A READ before printing its banner, and this boot
            // took >900s to get there, so a fixed-timeout "run" Step TIMED OUT and the next command was
            // typed into the still-starting loader and eaten as the banner trigger. Fix: type run, wait for
            // the pre-banner park, send a CR to trigger the banner, THEN wait for the real Nll: prompt.
            Type("run");
            if (RunUntilParkedOnInput(1_200_000)) Type("");   // pre-banner read -> trigger the banner

            // ── REGISTER WP-DUMMY-ENCRYPT WITH A CORRECTED DESC ──
            // Rename the default dir/user FIRST so COPY-DOMAIN writes pack-local segment names.
            // MEASURED (register runs 1+2): the two-line form did NOT prompt - "rename-default-..."
            // returned to Nll: and the bare "(PACK-ONE:SYSTEM)" then answered "No such command". So
            // H.02 takes the argument INLINE. If it does prompt after all, the "directory" markers
            // catch it and the next line answers.
            // MEASURED (register v4): the INLINE form did NOT set the default - COPY-DOMAIN then wrote the
            // segment refs with the LED-floppy directory (211160B03-XX-01D:FLOPPY-USER) and PLACE-SEGMENT
            // failed "DIRECTORY NOT ENTERED". The install fixture's WORKING form is TWO-STEP: the command
            // alone, then answer its "New-directory" prompt. Wait for the real Nll: prompt first so the
            // command is not eaten during the loader's ~7-min startup.
            RunUntilAny(ConsoleLength(), 300_000, "Nll:", "NLL:");   // the actual command prompt (after banner)
            RunFor(3000);
            Step("rename-default-directory-and-user", 120_000,
                 "New-directory", "directory", "DIRECTORY", "Nll:", "NLL:");
            Step("(PACK-ONE:SYSTEM)", 120_000, "Nll:", "NLL:");

            // Before-state (what the current user has registered).
            Step("list-domain", 60_000, "Domain-name", "Domain name", "domain", "NLL:", "Nll:");
            Step("", 60_000, "NLL:", "Nll:", "@");

            // Copy the staged domain from DOMAIN-USER into a NEW domain on SYSTEM. Source carries
            // (dir:user); destination is quoted to create it. Long timeout - it copies the segments.
            // ENV-parameterised so the same fixture registers different source domains:
            //   CONVDOM_SOURCE (default the WP-DUMMY staged domain), CONVDOM_DEST (<=16 chars),
            //   CONVDOM_EXPORT (the pack to write out).
            string cdSource = Environment.GetEnvironmentVariable("CONVDOM_SOURCE") ?? "(PACK-ONE:DOMAIN-USER)WP-DUMMY-ENCRYPT";
            string cdDest = Environment.GetEnvironmentVariable("CONVDOM_DEST") ?? "WPD-COPY";
            string cdExport = Environment.GetEnvironmentVariable("CONVDOM_EXPORT") ?? Path.Combine(TestContext.CurrentContext.WorkDirectory, "BIGDISK0-L-CONVDOM-REG.IMG");
            Step("copy-domain", 60_000, "Source-domain", "Source", "source", "SOURCE", "NLL:", "Nll:");
            Step(cdSource, 60_000,
                 "Destination-domain", "Destination", "destination", "DESTINATION", "NLL:", "Nll:");
            // Dest name MUST be <= 16 chars (install doc: names >16 give TOO LONG PARAMETER).
            Step("\"" + cdDest + "\"", 300_000, "NLL:", "Nll:");

            // After-state: did the domain register?
            Step("list-domain", 60_000, "Domain-name", "Domain name", "domain", "NLL:", "Nll:");
            Step("", 60_000, "NLL:", "Nll:", "@");
            Step("exit", 60_000, "N500:", "@");

            // ── WRITE OUT THE PACK WITH WPD-COPY PROPERLY REGISTERED ──
            // MEASURED v6 (2026-09-10): rename-default + COPY-DOMAIN now run CLEAN and register WPD-COPY
            // with correct (PACK-ONE:SYSTEM) segment refs. Running CONVERT-DOM in this SAME boot after the
            // loader failed (convert-dom did not banner; the source went to N500: and executed WPD-COPY ->
            // PROTECT VIOLATION). So split it: export the registered pack here and convert in a FRESH boot
            // (Nd500_ConvertDom_ConvertWpDummy_... against RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-CONVDOM-REG.IMG).
            ExportPack(cdExport);

            DumpConsole("register-domain");
            string seen = ConsoleText();
            char[] flat = seen.ToCharArray();
            for (int i = 0; i < flat.Length; i++) flat[i] = (char)(flat[i] & 0x7F);
            seen = new string(flat);
            // The domain registered iff the post-copy LIST-DOMAIN shows it and COPY-DOMAIN did not error.
            Assert.That(seen, Does.Contain(cdDest),
                "COPY-DOMAIN did not register " + cdDest + ". Read the transcript:\r\n" + Tail(seen, 1200));
            Assert.That(seen, Does.Not.Contain("DIRECTORY NOT ENTERED"),
                "COPY-DOMAIN wrote segment refs to a non-entered directory - rename-default did not set the " +
                "default to (PACK-ONE:SYSTEM). Read the transcript:\r\n" + Tail(seen, 1200));
        }

        [Test]
        public void Nd500_PlaceDomain_FromNllFloppy_Capture()
        {
            // NOTE (2026-07-19): mounting the NLL floppy on fd0 CRASHES SINTRAN boot (FloppyDMA +
            // media, hard host crash). Per Ronny's chosen path, the LINKAGE-LOAD-H02 domain +
            // DESCRIPTION-FILE were instead copied into the BIGDISK SMD image under FLOPPY-USER with
            //   ndtool --put <file> FLOPPY-USER/NAME:TYPE  (see the harness memory note),
            // so it is reachable on the SYSTEM pack (PACK-ONE) as (FLOPPY-USER)LINKAGE-LOAD-H02 with
            // NO floppy device and NO ENTER-DIRECTORY. This test assumes those files are present.

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // Confirm SINTRAN sees the domain files we copied in (proves the SMD-side prep worked).
            // LIST-FILES prompts "OUTPUT FILE:" - answer with an empty CR to list to the terminal.
            Step("list-files (FLOPPY-USER)LINKAGE-LOAD-H02", 30_000, "OUTPUT FILE", "@");
            Step("", 30_000, "@"); // OUTPUT FILE: -> terminal

            // Into the ND-500 monitor and place + inspect + run the domain (phase D).
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");
            Step("place-domain (FLOPPY-USER)LINKAGE-LOAD-H02", 120_000, "N500:");
            Step("list-active-segments own", 30_000, "N500:");
            Step("list-process-table-entry own", 30_000, "N500:");
            // RUN: the activation. NLL: = domain executed and produced terminal output (the payoff).
            Step("run", 120_000, "NLL:", "N500:");
            // If NLL started, leave it cleanly; otherwise this just returns to N500:.
            Step("exit", 30_000, "N500:", "@");

            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            DumpConsole("placedomain");
        }

        /// <summary>Attach a REAL CpuND500 to the 3022 NOW (mid-run), if one is not already
        /// attached. Boot + login run servicer-only (reliable, matches the app); the real ND-500
        /// engine is only needed from RUN onward. AttachRealCpu detaches the default SimulatedND500,
        /// forwards the SAME shared MPM (so segments PLACE-DOMAIN already wrote persist), installs the
        /// bridge (ProcessHost/MonitorCallSink/TrapSink -> disables the emulated MON layer), and starts
        /// the CPU thread PARKED (StopMode.WAIT). The ND500 activate is synchronous on the IOX thread.</summary>
        /// <summary>
        /// True when the ND-500 is parked waiting for TERMINAL INPUT rather than still working.
        /// </summary>
        /// <remarks>
        /// Both conditions are required and neither is sufficient:
        ///  - the CPU is WAIT-parked, so it is stopped rather than executing.
        ///  - its most recent monitor call was <c>MON 1B</c> (InByte - MCTAB 005621B, worker
        ///    YFGET=026576), so what it is stopped FOR is a read.
        /// <para>
        /// A WAIT park alone means nothing here: every forwarded MON parks the CPU, so a program
        /// mid-way through ordinary work looks identical. Pairing the park with the CALL is what
        /// separates "waiting for the operator" from "waiting for SINTRAN" - and those must not
        /// be treated alike, because prodding the second one injects a keystroke into a prompt
        /// that has not happened yet.
        /// </para>
        /// Returns false when there is no CPU or no MON log, so a missing instrument can never
        /// be read as "it is waiting for input".
        /// </remarks>
        /// <returns>
        /// True only if the CPU is WAIT-parked on a MON 1B read.
        /// </returns>
        /// <summary>
        /// Pump until the CPU is parked on a terminal read, or the timeout expires.
        /// </summary>
        /// <remarks>
        /// Returns the MACHINE's own answer to "are you waiting for me", not a guess from elapsed
        /// time. False means the timeout ran out with the CPU never parking on a MON 1B - which is
        /// a finding ("it is still working, or it is stuck"), not a reason to type anyway.
        /// </remarks>
        private bool RunUntilParkedOnInput(int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (IsParkedOnInput()) return true;
                RunFor(100);
            }
            return IsParkedOnInput();
        }

        private bool IsParkedOnInput()
        {
            // MICROWORD LANE (2026-09-19): no functional CPU and no bridge MON log here, so this
            // returned false and the prod never fired - LINKER-B01 sat in its startup MON 1B read
            // for ~26 minutes until something else arrived. The same question, answered by the
            // engine: back in IDLE, and the last STOP it answered was a monitor-call stop
            // (STOPR 1) for MON 1B (MCNO 1). Measured: both lanes execute LINKER identically up to
            // that read (0xB004E759); the functional lane found a CR already waiting (0x8D), the
            // microword lane did not.
            if (_microwordAdapter != null)
            {
                return _microwordAdapter.EngineIdle
                    && _microwordAdapter.LastStopStopr == 1
                    && _microwordAdapter.LastStopMcno == 1;
            }
            if (_nd500cpu == null || _bridge == null) return false;
            if ((_nd500cpu.StopMode & StopMode.WAIT) == 0) return false;

            var log = _bridge.MonCallLog;
            if (log == null || log.Count == 0) return false;

            // Walk back past the servicer's own annotation lines to the last real MON entry.
            for (int i = log.Count - 1; i >= 0 && i >= log.Count - 8; i--)
            {
                string line = log[i];
                int at = line.IndexOf("MON ", StringComparison.Ordinal);
                if (at < 0) continue;
                return line.Substring(at).StartsWith("MON 1B ", StringComparison.Ordinal);
            }
            return false;
        }

        private void AttachRealCpuNow()
        {
            // Guard on _bridge, NOT on _nd500cpu. _bridge is what actually means "a real CPU is
            // attached to THIS machine"; _nd500cpu only means "one was built at some point". A
            // stale CPU object from a previous test made the old guard skip the attach entirely
            // and report the result as a swapper failure (see TearDown). Keyed this way, a leaked
            // field can no longer cause a silent no-attach - it would attach a second CPU, which
            // fails loudly instead.
            if (_bridge != null || _microwordAdapter != null) return;
            // MICROWORD ORACLE LANE: attach the REAL CONT-STORE-10611 microcode engine behind this
            // 3022 (via NDBusND500IF.AttachMicrowordCpu) instead of the functional CpuND500, so the
            // SAME forwarded convert runs through real microcode. Env-gated (inert unless
            // RETROCORE_ND500_MICROWORD_CS names a 147456-byte CONT-STORE-10611.DATA), so no other
            // test/session is affected. See _microwordAdapter's remark.
            {
                var _mwCs = Environment.GetEnvironmentVariable("RETROCORE_ND500_MICROWORD_CS");
                if (!string.IsNullOrEmpty(_mwCs))
                {
                    var _mwStore = new RetroCore.CPU.Microcode.ND500UC.ControlStore();
                    _mwStore.LoadImage(_mwCs);
                    _microwordAdapter = _nd500if.AttachMicrowordCpu(
                        new RetroCore.CPU.Microcode.ND500UC.CpuND500UC(_mwStore));
                    // Stop log on this lane, printed with the run report (see "MICROWORD stop log").
                    _microwordAdapter.StopLog = new List<string>();
                    // Opt-in (ND500UC_TRAPREC=1): the per-trap 46B record. Off by default
                    // because a refaulting run posts thousands; see the dump block for why the
                    // servicer's page-fault census cannot answer on this lane.
                    if (Environment.GetEnvironmentVariable("ND500UC_TRAPREC") == "1")
                        _microwordAdapter.TrapRecordLog = new List<string>();
                    // Opt-in (ND500UC_PT_DUMP=psn:hexAddr[,psn:hexAddr...]): the classic table walk
                    // at every process restart, with this lane's translation-buffer answer beside
                    // it. Targets are explicit because a probe aimed by inference reports true and
                    // irrelevant things forever. Plan item X5.
                    _microwordAdapter.ArmPageTableDump(
                        Environment.GetEnvironmentVariable("ND500UC_PT_DUMP"));
                    Flush($"[MICROWORD] attached CONT-STORE-10611 engine from {_mwCs} "
                        + $"(loaded={_microwordAdapter.ControlStoreLoaded})");
                    return;
                }
            }
            var nd500mem = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, Nd500MemBytes - 1, "RAM").Build();
            _nd500cpu = new CpuND500(new RetroCore.CPU.ND500.Registers(), nd500mem);
            // Arm the demand-event ring so DumpDemandTrail can report the demand/grow counters and the
            // per-event trail. Opt-in via RETROCORE_ND500_DEMAND_TRAIL=<depth> so other tests/sessions
            // that share this fixture are unaffected. (2026-09-10; the ASI demand-zero it was built to verify was removed 2026-09-18.)
            { var _dtd = Environment.GetEnvironmentVariable("RETROCORE_ND500_DEMAND_TRAIL"); if (!string.IsNullOrEmpty(_dtd) && int.TryParse(_dtd, out var _dtdN)) _nd500cpu.DemandTrailDepth = _dtdN; }
            // Physical-write watch on the PS_ASI PTE table pages (psn11 0x007FC800 / psn12 0x007FB000),
            // opt-in via RETROCORE_ND500_PHYSWATCH_ADDR (hex) + _SPAN (hex bytes). Captures each store's
            // physical address, value and the C# writer stack, to answer whether SINTRAN's psn12 PTE store
            // lands where our MMU reads it. (2026-09-10, residency store/read-address mismatch dig.)
            { var _pw = Environment.GetEnvironmentVariable("RETROCORE_ND500_PHYSWATCH_ADDR"); if (!string.IsNullOrEmpty(_pw)) { RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddr = Convert.ToUInt32(_pw, 16); var _pws = Environment.GetEnvironmentVariable("RETROCORE_ND500_PHYSWATCH_SPAN"); RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchSpan = string.IsNullOrEmpty(_pws) ? 0x100u : Convert.ToUInt32(_pws, 16); RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchMax = 4000; RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchLog.Clear(); } }
            // ── INSTRUCTION TRACE: WHERE DID ALIGNMENT GO WRONG? ──────────────────────────────
            //
            // MEASURED 2026-08-29. On the LINKAGE-LOADER run our CPU trapped with P1=0xB0013E7E,
            // and disassembling the SHIPPED PSEG with nd500-dis shows there is NO instruction
            // boundary there. The real stream is
            //     0x13E79: FC AD D1 0B   w sha  r2,$0xB    (four bytes)
            //     0x13E7D: 0E 4C         w3 :=  b.0x30
            //     0x13E7F: FC AD D2 0B   w sha  r3,$0xB
            // so we are ONE BYTE LATE and decoding mid-instruction. The bogus operand that
            // followed - PREINDEXED with a -1378743526 displacement, producing 0xBDD21319 and the
            // swapper's "Illegal physical segment" - is an artefact of the wrong offset, not
            // anything the program asked for.
            //
            // WHICH instruction over-read is NOT settled, and cannot be settled by reading our own
            // decoder: the decoder is what is under suspicion. This ring records the PCs we
            // actually retired, so the first one that disagrees with nd500-dis names the culprit.
            //
            // FROZEN at the faulting P rather than dumped at the end: the run continues for
            // minutes afterwards and a live ring would overwrite the approach long before
            // DumpConsole. Freeze-at-address keeps the instructions BEFORE the event, which is the
            // half that matters. 512 deep so the trail reaches back past the enclosing call.
            _nd500cpu.InstructionTraceDepth = 512;
            _nd500cpu.TraceFreezeAtAddress = 0xB0013E7E;
            // ND500_ITRACE_DEPTH / ND500_ITRACE_WINDOW=lo-hi (2026-09-02): a deep,
            // P-windowed trace keeps EVERY visit to a code region across the whole
            // run - the divergence hunt needs the loader's path through 0xB001D4xx,
            // which the 512-entry ring holds only at the moment of a freeze. With a
            // window and no freeze address, the ring end-of-run holds the whole path
            // through the window.
            {
                string depth = Environment.GetEnvironmentVariable("ND500_ITRACE_DEPTH");
                if (!string.IsNullOrWhiteSpace(depth) && int.TryParse(depth.Trim(), out int d) && d > 0)
                {
                    _nd500cpu.InstructionTraceDepth = d;
                    _nd500cpu.TraceFreezeAtAddress = 0;      // a windowed keep-all run does not freeze
                    Flush($"[ITRACE] depth set to {d} (ND500_ITRACE_DEPTH); freeze disabled");
                }
                if (Environment.GetEnvironmentVariable("ND500_ITRACE_KEEPFIRST") == "1")
                {
                    _nd500cpu.TraceKeepFirst = true;
                    _nd500cpu.TraceFreezeAtAddress = 0;
                    Flush("[ITRACE] keep-first mode (ND500_ITRACE_KEEPFIRST): the ring holds the FIRST N recorded");
                }
                string win = Environment.GetEnvironmentVariable("ND500_ITRACE_WINDOW");
                if (!string.IsNullOrWhiteSpace(win))
                {
                    int dash = win.IndexOf('-');
                    if (dash > 0
                        && uint.TryParse(win.Substring(0, dash).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint lo)
                        && uint.TryParse(win.Substring(dash + 1).Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint hi))
                    {
                        _nd500cpu.TraceWindowLow = lo;
                        _nd500cpu.TraceWindowHigh = hi;
                        Flush($"[ITRACE] P-window armed on 0x{lo:X8}..0x{hi:X8} (ND500_ITRACE_WINDOW)");
                    }
                }
            }
            // ND500_TRACE_FREEZE=<hex P> overrides the freeze address (2026-09-02):
            // the lane comparison for the linkage loader needs B/R/W1 at ONE
            // instruction (0xB001D663, the store that zeroes a return address
            // on the microword lane) on both lanes, and this ring is the
            // functional lane's only per-instruction register record.
            {
                string tf = Environment.GetEnvironmentVariable("ND500_TRACE_FREEZE");
                if (!string.IsNullOrWhiteSpace(tf)
                    && uint.TryParse(tf.Trim().Replace("0x", "").Replace("0X", ""),
                        System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint tfa))
                {
                    _nd500cpu.TraceFreezeAtAddress = tfa;
                    Flush($"[ITRACE] freeze address overridden to 0x{tfa:X8} (ND500_TRACE_FREEZE)");
                }
            }
            // WHO CLOBBERS arg2. ENTT wrote the correct resume address at B+24 and RETT read a
            // mid-instruction address there, so a third party stores to that word while the
            // handler runs. ENTT arms the recording watchpoint on the frame it actually built,
            // so this cannot mis-fire onto a stale frame base and report a fake zero.
            // arg2 is SETTLED (the guest does arg2 += 24 on purpose, and the ordering proves
            // the resume is downstream), so the watch is repointed at the DIVISOR cell.
            // ArmTrapArg2Watch OFF: it re-points WatchRecordAddress at the frame on every
            // ENTT, which would silently steal the watch back at seq 52.
            _nd500cpu.ArmTrapArg2Watch = false;

            // ── THE COLLISION EXPERIMENT (2026-08-29) ──────────────────────
            // ArmTrapArg2Watch above starts recording only AFTER the first ENTT has
            // written the frame, so it is STRUCTURALLY BLIND to the one question now
            // open: was 0xB0215428 already in use by the guest BEFORE any trap frame was
            // built there? A post-ENTT watch can never see a pre-ENTT write, so a clean
            // result from it would be a fake negative.
            //
            // Arming the SAME address from the start closes that. Both trap records
            // measured B=0xB0215410, so B+24 = 0xB0215428 is a known constant for this
            // build; the dump below prints the frame base ENTT actually used, so a moved
            // base shows up as a mismatch rather than as a silent zero.
            //
            // The hit list keeps the FIRST 64 and counts the rest, which is the right way
            // round HERE - the earliest accesses are exactly what this asks about.
            // THE ZERO DIVISOR. 0x1C78D does `w1 / $0xB00127B8+` and read ZERO, while the
            // shipped PSEG holds 0xC201A0C3 at that offset. The operand mode is PINNED on the
            // real microcode (DivOperandModeOracleTests): the divisor IS the word at this
            // address, so the ea is right and the question is genuinely what memory holds.
            // Reads AND writes are recorded, which is the second signal that separates
            // 'never loaded' from 'written zero by something'.
            _nd500cpu.WatchRecordAddress = 0xB00127B8;

            // THE READ TRAIL - the instrument that records what a data read RETURNED.
            // The recording watch cannot answer this: WatchHit.Value is documented meaningless
            // for reads, so its 'value=0x0' lines say nothing about what came back. The read
            // trail was built for exactly this and NEITHER lane has ever called it.
            // Windowed tightly to the divisor cell so the ring cannot fill with the boot.
            _nd500cpu.ReadTrailDepth = 64;
            _nd500cpu.ReadTrailMinVirtual = 0xB00127B0;
            _nd500cpu.ReadTrailMaxVirtual = 0xB00127C0;

            // ND500_READTRAIL_DEPTH / _LO / _HI (2026-09-12): override the read-value trail with a
            // chosen virtual window (records PC + VA + PA + width + VALUE for every read AND write in
            // range, keep-last). Used to capture the OUTPUT segment's page-table/index entry VALUES the
            // swapper's FINDX reads (~0x007FC000 region) - showing whether a fresh AccessType-3 file's
            // pages carry 0o75/0o76 (fn4-eligible) or are total-holes (id 0). Reading the resulting state
            // is DMA-agnostic: it shows what connect PRODUCED regardless of whether an ND-500-CPU store or
            // a DMA-from-ND-100 wrote it.
            {
                string rtd = Environment.GetEnvironmentVariable("ND500_READTRAIL_DEPTH");
                if (!string.IsNullOrWhiteSpace(rtd) && int.TryParse(rtd.Trim(), out int rd) && rd > 0)
                {
                    _nd500cpu.ReadTrailDepth = rd;
                    uint lo = 0, hi = 0;
                    string rl = Environment.GetEnvironmentVariable("ND500_READTRAIL_LO");
                    string rh = Environment.GetEnvironmentVariable("ND500_READTRAIL_HI");
                    if (!string.IsNullOrWhiteSpace(rl))
                        uint.TryParse(rl.Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out lo);
                    if (!string.IsNullOrWhiteSpace(rh))
                        uint.TryParse(rh.Trim().Replace("0x", "").Replace("0X", ""),
                            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out hi);
                    _nd500cpu.ReadTrailMinVirtual = lo;
                    _nd500cpu.ReadTrailMaxVirtual = hi;
                    Flush($"[READTRAIL] window override depth={rd} VA=0x{lo:X8}..0x{hi:X8} (ND500_READTRAIL_*)");
                }
            }

            _bridge = _nd500if.AttachRealCpu(_nd500cpu, startRunThread: true);
            // ALL-SOURCE MPM write watch (RAM level): the only hook that sees Port A (ND-100),
            // Port B (ND-500) and direct C# writes to the same cell. Armed on the psn12 PTE cell to
            // catch the writer of 0 that clears 0x0FDC after the populate (the refault/eviction).
            // Opt-in via RETROCORE_ND500_RAMWATCH_ADDR (hex machine addr) + _SPAN. (2026-09-10.)
            { var _rw = Environment.GetEnvironmentVariable("RETROCORE_ND500_RAMWATCH_ADDR"); if (!string.IsNullOrEmpty(_rw)) { var _ram = (RetroCore.CPU.ND500.SharedMemory.WriteWatchRam)_nd500cpu.PteProbeMpmRam(); if (_ram != null) { var _off = _ram.WatchWriteAtMachineAddress(Convert.ToUInt32(_rw, 16)); var _rws = Environment.GetEnvironmentVariable("RETROCORE_ND500_RAMWATCH_SPAN"); _ram.WatchWriteSpan = string.IsNullOrEmpty(_rws) ? 8u : Convert.ToUInt32(_rws, 16); _ram.WatchWriteMax = 60000; _ram.WatchWriteLog.Clear(); Flush($"[RAMWATCH] armed machineAddr=0x{Convert.ToUInt32(_rw, 16):X8} -> offset=0x{_off:X8} span=0x{_ram.WatchWriteSpan:X} ramInstance={_ram.InstanceId}"); } } }
            // The uncapped MON trail (ND500_MONLOG=<path>) - see the note at the Setup attach.
            // This is the attach the shared RunDomainUnderRealSintran runner actually uses.
            _bridge.OpenMonLogFromEnvironment();
            // (No swapper injection: SINTRAN places the REAL swapper executable itself - verified
            // 2026-07-19, phys 0x06F800 in the MPM window is byte-for-byte SWAPPER-K01.PSEG - and
            // the bridge maps it from SINTRAN's own page tables. Nothing to load here.)

            // SWAPPER-CRASH TRACE (2026-07-19): the 17B DEPRG fix lets the ND500 bring-up
            // reach 23B 3START, so the swapper (process 0) now genuinely executes on this
            // CpuND500 and traps "Illegal instruction code at 4000B". Stream the ND-500
            // instruction trace so we can see the exact start P (from the 21B image), the
            // path to 4000B, and the byte pattern that fails to decode (INVALID opcode).
            // The CPU thread is parked at WAIT until 3START, so nothing is written until the
            // swapper actually runs; it crashes after a bounded run (CPU locks), so the file
            // is self-limiting (no disk-fill risk). Full path echoed for the offline resolver.
            if (_traceNd500Swapper)
            {
                // PER-TEST FILE NAME. This used to be one fixed path shared by every test in the
                // class, which is fine for a single run and wrong for a batch: the previous test's
                // CpuND500 still held it open (Detach stops the run thread, it does NOT close the
                // trace writer), so the next EnableTraceFile threw
                //     IOException: the process cannot access the file ... used by another process
                // and the test died before it ever reached the machine. Naming the file after the
                // running test removes the collision AND makes each transcript identifiable.
                string traceName = "sintran-nd500-trace-"
                    + TestContext.CurrentContext.Test.Name.Replace("/", "-").Replace("\\", "-")
                    + ".txt";
                string nd500TracePath = Path.Combine(TestContext.CurrentContext.WorkDirectory, traceName);
                try { if (File.Exists(nd500TracePath)) File.Delete(nd500TracePath); } catch { }
                _nd500cpu.EnableTraceFile(nd500TracePath); _nd500cpu.Tracer = _nd500cpu.CreateDisassemblyTracer(); _nd500cpu.TracingEnabled = true;  // AutoFlush StreamWriter (CpuBase)
                Flush($"[D4] ND-500 swapper trace armed -> {nd500TracePath}");
            }
            Flush("[D4] real CpuND500 attached to 3022 (ND500), thread parked at WAIT (16 MB local bus + shared MPM Port B)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // PHASE D4 (ACCEPTANCE - architect microengine-track scoping 2026-07-19):
        // RUN a placed domain on the REAL CpuND500 and prove the domain start
        // address executes + produces MON-call terminal output (the NLL: prompt).
        //
        // This is the single assert that proves the whole loop end-to-end:
        //   PLACE-DOMAIN (segments -> ND-500 memory) -> RUN -> ACT50 activate ->
        //   servicer routes StartProcess to CpuND500.StartProcessFromRegisterImage
        //   -> the ND-500 executes at SA:26000006721 -> CALLG seg-31 MON call ->
        //   bridge -> ND-100 answers -> NLL: printed.
        //
        // Boot + login + PLACE-DOMAIN run servicer-only; the real CpuND500 is
        // attached just before RUN (AttachRealCpuNow) so the flaky boot path is
        // untouched. The RUN is driven through RunUntilAnyInstrumented so the
        // MICFU histogram tells us EXACTLY which mailbox path RUN takes (21B+23B
        // StartProcess = routed to the CPU, vs 22B StartProcessZero = the stubbed
        // swapper-start) and the ND-500 PC/stopMode shows whether it actually ran.
        //
        // OBSERVATIONAL FIRST: the RUN assert is NLL:-or-N500: (never fails) so one
        // run reveals the real behaviour; it is tightened to require NLL: once the
        // path is confirmed. Deferred per scoping: CNTXTSAVE-on-stop (R2-5) and the
        // ~17 stubbed edge instructions - logged, not blocking.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd500_D4_RunDomain_RealCpu_Capture()
        {
            _nd500if.RegisterTrace = AppendTrace3022;
            _busFlushedSeq = -1;

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // SET-AVAILABLE, AFTER login and BEFORE @nd-500 (Ronny, 2026-07-31; mirrors the octobus
            // harness). Without it the ND-500 monitor command is not present and @nd-500 answers
            // "NO SUCH FILE NAME" instead of entering the monitor. See the octobus FullFlow harness.
            int atAvail = ConsoleLength();
            Type("set-avail");
            Assert.That(RunUntilAny(atAvail, 60_000, "@"), Is.GreaterThanOrEqualTo(0), "set-avail -> @");

            // Into the ND-500 monitor.
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");

            // Attach the real ND-500 engine NOW, then place + inspect the domain.
            // NOTE (D4 investigation 2026-07-19): do NOT re-run LOAD-SWAPPER/START-SWAPPER here.
            // On this SINTRAN-L image LOAD-SWAPPER loads the 128-bit CONTROL STORE and STOPS the
            // micro clock (STATUS ND500MicroClockStopped 0x0200), after which PLACE-DOMAIN emits
            // only bare micro-clock activates (mar=0) and loads NO segments - i.e. re-init makes
            // the state WORSE. The clean path (attach -> place-domain) loads segments via 14B
            // ResidentWrite as expected; the RUN blocker is upstream regardless. See finding doc.
            AttachRealCpuNow();
            Flush(Nd500StateLine("after attach (parked)"));

            // MPM5 access ring buffers: watch the exact MESSBUFF the swapper RIOMs (ND-100 byte
            // 0x420E30 = word 0x210718, 15 words). We want the ORDERING of writes vs reads there:
            // does anyone WRITE the MSWIN message body BEFORE the swapper reads it, or does the
            // swapper only ever read a stale/zero block? Tight 48-byte window, both R and W, and a
            // bumped capacity (1024) so the whole interleaving survives - demonstrates the per-test
            // size knob (SetCapacity). The thread id separates ND-100 (SINTRAN) from ND-500.
            // WRITES-ONLY over the whole MESSBUFF neighbourhood, capacity large enough to hold
            // ALL writes (~5.4k) so none are flushed by the read flood. This definitively answers
            // "is byte 0x420E30 (and the message body) ever WRITTEN, by whom (thread), with what?".
            _nd500if.MpmTrace.SetCapacity(8192);
            _nd500if.MpmTrace.EnableWindow(0x00420E00, 0x00000200);
            _nd500if.MpmTrace.CaptureReads = false;

            // ND-500 CPU-side view of the SAME region: shows the swapper's own reads of the
            // MESSBUFF with the CPU PC and Instruction/Data tag - i.e. which swapper instruction
            // touches it and in which space. Normalised to the ND-100 physical address so it lines
            // up with the raw ring above.
            if (_nd500cpu != null)
            {
                _nd500cpu.MpmActivityTrace.SetCapacity(1024);
                _nd500cpu.MpmActivityTrace.EnableWindow(0x00420E30, 0x00000030);
            }

            // Instrumented PLACE-DOMAIN captures the swapper-start mechanism. VERIFIED (D4 carve): on
            // this ND-5800 image PLACE-DOMAIN drives "> Loading Control Store" / "> Loading Swapper"
            // via the MICRO-CLOCK / control-store path (LCON5 ctrl 0x20/0x24, STATUS 0x0200), NOT the
            // ND500 21B(image)+22B(start) mailbox sequence - so the swapper is 128-bit control-store
            // microcode the functional CpuND500 cannot execute. The MICFU histogram / ND-500 PC show it.
            int atPlace = ConsoleLength();
            Flush("=====[ N500: place-domain (instrumented) ]===== (wait: N500:)");
            // TRIGGER-GATED trace: confine the file to the CS-load loop region [0xD000,0xE000) - the
            // OLDLO/LWRTG verify loop where FEILV fires. The 2026-07-19 ungated run PROVED place-domain
            // never leaves this loop (0 place-chain visits), so gating here captures ~400k instructions
            // of ONLY the failing verify - with register values - instead of GBs of mixed noise.
            // Widened to [0xD000,0xEA00) so it ALSO captures SPLAC (0xE85F) / ENDPL (0xE90D) if the
            // place-chain is reached during PLACE-DOMAIN. Prior runs showed the ND-100 stuck in the
            // CS-load verify loop [0xD000,0xE000) with 0 place-chain visits; this confirms whether
            // that is still true and, if the chain IS reached, shows ENDPL's register state (is it
            // blocked waiting on the swapper's fn-5 mailbox answer -> S500S never built -> RUN fails).
            ArmNd100Trace("place-domain", 0xD000, 0xEA00);
            Type("place-domain (FLOPPY-USER)LINKAGE-LOAD-H02");
            int placeIdx = RunUntilAnyInstrumented(atPlace, 120_000, "N500:");
            DisarmNd100Trace("place-domain");
            string placeTail = ConsoleText();
            Flush(placeTail.Length > atPlace ? placeTail.Substring(atPlace).TrimEnd() : "(no output)");
            Flush(Nd500StateLine("after PLACE-DOMAIN"));
            // Which mapping went in, and - if the swapper trapped - the EXACT MMU check that
            // rejected it. "PROTECT VIOLATION" alone has several possible causes.
            Flush($"[SWAPMAP] InstallSwapperMapping: {_bridge.LastSwapperMapReport}");
            Flush($"[SWAPMAP] LastProtectionViolation: {_nd500cpu?.LastProtectionViolation ?? "(none)"}");
            Flush($"[SWAPMAP] LastPageFault: {_nd500cpu?.LastPageFault ?? "(none)"}");
            // The swapper's MON 377B exchange: it asks SINTRAN for the SWPINFO pointer that its RIOM
            // needs (DSEG 0x240B4). If SINTRAN's write-back never lands there, RIOM transfers to ~0.
            Flush($"[SWAPMAP] LastRiomDecode: {_nd500cpu?.LastRiomDecode ?? "(none)"}");
            // What RIOM actually delivered: the message the swapper read (DSEG 0x240BC -> phys
            // 0x24800+0x240BC) next to the ND-100 source it came from (word 0x210718 = byte
            // 0x420E30). If the two differ, the transfer read the wrong physical address.
            {
                var a = new StringBuilder();
                var b = new StringBuilder();
                for (int i = 0; i < 16; i++)
                {
                    a.Append($"{_nd500if.ReadSharedMemoryByte(0x24800 + 0x240BC + (uint)i):X2} ");
                    b.Append($"{_nd500if.ReadSharedMemoryByte(0x420E30 + (uint)i):X2} ");
                }
                Flush($"[SWAPMAP] RIOM buffer  @DSEG+0x240BC: {a}");
                Flush($"[SWAPMAP] ND-100 source @0x420E30   : {b}");
            }
            var mc = _bridge.MonCallLog;
            Flush($"[SWAPMAP] MON-call exchange ({mc.Count} entries):");
            for (int i = 0; i < mc.Count; i++)
                Flush($"[SWAPMAP]   {mc[i]}");
            Flush($"[D4] place-domain marker index = {placeIdx}");
            BusDelta("place-domain");
            Step("list-active-segments own", 30_000, "N500:");
            Step("list-process-table-entry own", 30_000, "N500:");

            // RUN: the activation. Instrumented so the MICFU histogram + ND-100 PC
            // histogram + ND-500 PC/stopMode reveal exactly what RUN triggers.
            int atRun = ConsoleLength();
            Flush("=====[ N500: run ]===== (instrumented; wait: NLL: | N500:)");
            // TRIGGER-GATED trace: confine the file to the place-chain region [0xE400,0xEA00). This
            // now INCLUDES SPLAC (164137B=0xE85F) and ENDPL (164415B=0xE90D) - the routines that
            // build the S500S process array from the swapper's mailbox ANSWERS and thus gate RUN's
            // "well defined program" precondition. If RUN reaches them, the trace shows their
            // register state (are they blocked waiting on the swapper's fn-5 answer?); if the file
            // stays empty, the precondition path never reaches the chain (blocked upstream).
            ArmNd100Trace("run", 0xE400, 0xEA00);
            Type("run");
            int idx = RunUntilAnyInstrumented(atRun, 120_000, "NLL:", "N500:");
            DisarmNd100Trace("run");
            string runTail = ConsoleText();
            Flush(runTail.Length > atRun ? runTail.Substring(atRun).TrimEnd() : "(no output)");
            Flush(Nd500StateLine("after RUN"));
            DumpSwapperMapping("after RUN");
            // MESSBUFF-window MPM5 traces (both R and W, chronological). The decisive question:
            // is byte 0x420E30 ever WRITTEN before the swapper reads it? A W preceding the swapper's
            // R = SINTRAN populated the message; only R = the swapper read a stale/zero block.
            //   - raw ring: every side (thread id separates ND-100/SINTRAN vs ND-500).
            //   - nd500-cpu ring: the swapper's OWN accesses with PC + I/D space tag.
            Flush("[SWAPMAP] MESSBUFF raw MPM trace (all sides, thread-tagged):");
            Flush(_nd500if.MpmTrace.Dump());
            if (_nd500cpu != null)
            {
                Flush("[SWAPMAP] MESSBUFF ND-500 CPU trace (PC + I/D space):");
                Flush(_nd500cpu.MpmActivityTrace.Dump());
            }
            BusDelta("run");
            Flush($"[D4] RUN marker index = {idx} (0=NLL:, 1=N500:, -1=timeout)");

            Step("exit", 30_000, "N500:", "@");
            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            _nd500if.RegisterTrace = null;
            DumpConsole("d4-rundomain");
            DumpTrace3022("d4-rundomain");

            // OBSERVATIONAL: do not fail on N500: yet - the transcript + histograms
            // are the deliverable of this first run. Tighten to Is.EqualTo(0) (NLL:)
            // once the path is confirmed end-to-end.
            Assert.That(idx, Is.GreaterThanOrEqualTo(0), "RUN returned to some prompt (NLL: or N500:) - did not hang");
        }

        // ─────────────────────────────────────────────────────────────────────
        // PHASE 1 MILESTONE - CPU-STAT UNDER REAL SINTRAN
        // Plan: ND5000UC/PRIORITY-PLAN-2026-08-24-REAL-SINTRAN-DOM.md, items 1.1-1.4.
        //
        // MON PATH: REAL SINTRAN over the 3022 bus. NOT the C# SintranEmulation layer.
        //
        // WHY THIS TEST EXISTS AT ALL. On 2026-08-24 CPU-STAT was run in
        // RetroCore.CPU.ND500.Tests\Sintran\TestMON_RealProgramRun.cs, printed a perfect identity report
        // ("CPU type 4", "Micro prog vers. 11930", "System type 5800", 48 MON calls, clean MON 0B
        // LEAVE) and was reported as the project goal being met. It was not: there was no ND-100,
        // no SINTRAN, no bus and no microcode in that run. Our own C# MON layer answered every
        // call, and the identity values it "decoded" were values we had handed it - the test even
        // asserts the string it prints. THE OUTPUT OF A FAKE RUN AND A REAL RUN LOOK THE SAME.
        //
        // So this test does not trust the console. It asserts the PATH:
        //   * EmulatedMonPathMarker.Count must stay 0  - the C# layer answered nothing, ever.
        //   * _bridge.RealSintranMonRoundTrips         - answers that came back from the ND-100
        //                                                (24B 3MONCO / 26B 3WMONCO).
        // Console output from the domain with ZERO round-trips is a FAILURE, not a success.
        //
        // OBSERVATIONAL ON THE OUTCOME, HARD ON THE PATH. Per the plan's rule 2, "a real failure
        // on the real path beats a green test on the fake one" - the expected blockers (the
        // swapper stall, PIA never set at 3START, seg-1 data-MMS off) are all still open, so this
        // is expected to stop short of a full identity report for now. The transcript naming WHERE
        // it stopped is the deliverable. What must NEVER happen is a pass produced by falling back
        // to the emulated MON layer, and that is what the assertions guard.
        //
        // THE PACK: mounted from CpuStatImagePath (BIGDISK0-L-CPUSTAT.IMG), the only pack on
        // this box carrying (SYSTEM)CPU-STAT:DOM. Setup selects it from this test's NAME, which
        // must therefore keep containing "CpuStat".
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd500_CpuStat_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("cpu-stat", "CPU type", "CPUSTAT");

        /// <summary>
        /// LED-FORTRAN-A01 on the same real-SINTRAN path.
        /// <para>
        /// WHY A SECOND PROGRAM. CPU-STAT cannot finish on an L-version pack: its runtime init
        /// calls MON 422B (GSWSP, get scratch segment) FIRST, and this SINTRAN answers K=1 /
        /// 1013B "illegal monitor call number". Four independent lines agree that the call is not
        /// implemented here - GSWSP has no symbol in N500-SYMBOLS (while its inverse FSWSP=066335
        /// and helper GSGNO=126253 both do), its S3SM5 vector slot 0x0284 is byte-proven zero, the
        /// live error, and the B30 microcode's MON-shortcut screen at 013614-013631 does NOT list
        /// 422B (so it is not being serviced locally either - that hypothesis was tested, not
        /// assumed). 422B belongs to the ND-500 LOADER monitor family 410B-427B.
        /// </para>
        /// <para>
        /// LED-FORTRAN calls no 422B. Its MON set is 513B/143B/504B/262B/144B/76B/74B/13B/4B/2B/
        /// 1B/0B - all ordinary, and 504B/144B additionally exercise the microcode shortcut paths
        /// (CALL_5XX inline buffer copy, CALL_WF wait variant). Checked across every preserved
        /// program: CPU-STAT, NC-A06, TEST-REAL and LINKER-B01 call 422B; CONVERT-DOM-A03,
        /// FILE-COMPARE, PLANC-500-G00, AUTOMAKE-500-C00, CODE-COVERAGE and LED-FORTRAN do not.
        /// </para>
        /// Not a guarantee it completes - it only removes the ONE known blocker.
        /// </summary>
        /// <summary>
        /// CROSS-LANE PROBE (2026-09-09): the ND-5000 lane runs LED-FORTRAN-A01 with the terminal
        /// type UNSET - LED-FORTRAN never asks for a type, goes straight to LED:, and on EXIT
        /// prints "Error code outside range" then 30x TRAP 44B read PV walking segment-0 physical
        /// 0x4, 0x8, 0xC... at P=0x0803F0F9 (ents $0x4C at 0x0803F0F3, then call MON 503B). Same
        /// binary, same recipe here: set-terminal-type,,0 explicitly, no answers, exit at LED:.
        /// The MON trail + TRAP lines in the test output are the answer; console capture is
        /// D:\sintran-boot-capture-ledfortran-notype-realsintran.txt.
        /// </summary>
        [Test, Explicit("Cross-lane probe; needs the DOMS pack with LED-FORTRAN-A01")]
        public void Nd500_LedFortran_NoTerminalType_UnderRealSintran_RealCpu_Probe()
        {
            RunDomainUnderRealSintran(
                "led-fortran-a01", "LED:", "LEDFORTRAN-NOTYPE",
                new[]
                {
                    "set-terminal-type,,0",
                    "create-file (scratch)ledwork:data,20",
                },
                // LED-FORTRAN does ask, MEASURED 2026-12-29 on this interface: it prints the list of
                // terminal types and "What is your terminal type?". A bare CR is answered with
                // "This terminal type is unknown", over and over. So answer 93, as the LED-B03
                // test without a terminal type does.
                inputs: new[] { "93", "93", "93" },
                monitorCommands: new[]
                {
                    "open-file (scratch)ledwork:data,100,wx",
                    "list-open-files",
                });
        }

        [Test]
        public void Nd500_LedFortran_UnderRealSintran_RealCpu_Capture()
        {
            // SET-TERMINAL-TYPE WORKS - MEASURED 2026-08-27, and it is the whole fix.
            //
            // Before it, LED printed the entire SINTRAN terminal-type table and stopped at
            // "Terminal type ", and the harness's bare CR answered that with an empty string:
            //     THIS TERMINAL TYPE IS UNKNOWN
            //     TERMINAL TYPE?
            // three times over, once per prod. After it the table does not appear ANYWHERE in the
            // run - not once in 26,692 lines - so LED's MON 16B MGTTY enquiry is being answered
            // and it never asks. 93 = Tandberg TDV 2200/9S ND-NOTIS, taken from the table LED
            // itself printed rather than from a manual. The setting is PER TERMINAL, so it has to
            // be run in this session and cannot be assumed from the pack.
            //
            // NO TYPED FALLBACK, DELIBERATELY - and it was removed after being measured, not
            // reasoned away. The first version of this test also passed "93" as the prod input in
            // case LED asked anyway. With the type question gone, LED instead parks on MON 1B
            // PRINTING NO PROMPT AT ALL, so the "93" was typed into its first real command line
            // and LED answered "NO SUCH PAGE" - it read 93 as a page reference. That is the exact
            // mistake the prod is supposed to prevent: an answer aimed at one question landing in
            // another. A bare CR is the honest probe here, because what LED wants on that line is
            // NOT established - it prints nothing to say.
            // [D] "NO SUCH PAGE" is attributed to LED rather than SINTRAN because it arrives
            // after LED's own screen-paint escape sequence and before the N500: prompt returns.
            // That is placement, not proof, and it is not marked [V].
            //
            // THE MARKER IS "LED:", THE COMMAND PROMPT - RETIRED "PL10" ON 2026-09-02. PL10 is
            // part of the screen-INIT escape sequence LED sends first
            //     ESC[30;7;80l ESC[62;62h PL10 PL20 PL30 PL40 ESC[1;1H
            // and proves only that the program produced OUTPUT. That is the same class of
            // placeholder BM-FILERE passed on for weeks while measuring nothing. The measured run
            // of 2026-09-01 13:35 (D:\sintran-boot-capture-ledfortran-realsintran.txt, WITH the
            // create-file/open-file steps below) shows what follows that init:
            //     ESC[2;1H Home Command Window  May 26, 1987.  ...  ESC[1;7mMain  ...  ESC[1;1HLED:
            // then the program took "exit" and printed "<Exit LED Editor>". "LED:" is the editor
            // sitting at its own command prompt waiting for a command - that is what RAN means
            // here, and it is the marker the LED-B03 TT93/TT6 fixtures already use. The earlier
            // note that the prompt "never appears at all" was written against an older run; the
            // 2026-09-01 capture shows it, taken from the recorded output and not from a manual.
            RunDomainUnderRealSintran(
                "led-fortran-a01", "LED:", "LEDFORTRAN",
                new[]
                {
                    "set-terminal-type,,93",
                    // A FILE FOR THE "FILE AS SEGMENT" ATTRIBUTE - the same step that made
                    // LED-B03 run to completion. Without it this program paints its screen
                    // and dies on NO SUCH PAGE, measured 2026-09-01. (SCRATCH) because on
                    // the L packs SYSTEM quota is exactly full; 20 pages given explicitly
                    // because CREATE-FILE prompts for the count and a prompting SINTRAN
                    // command eats the next scripted line as its answer.
                    "create-file (scratch)ledwork:data,20",
                },
                monitorCommands: new[]
                {
                    // 100B = 64 decimal, the bottom of the connect range and the number
                    // FSCNT asks for first. The :DATA type is mandatory - without it
                    // OPEN-FILE answers NO SUCH FILE NAME.
                    "open-file (scratch)ledwork:data,100,wx",
                    "list-open-files",
                });
        }

        /// <summary>
        /// LED-FORTRAN-A01 with SET-TERMINAL-TYPE ,,6 (VT100) - Ronny's explicit request
        /// 2026-09-15 ("Set-t-t,,6"). This is the CAPTURE that answers "why does running LED
        /// fail on RetroCore and work on nd500x" for the VT100 case: the transcript reports
        /// whether type 6 is in THIS pack's DDBTABLES table LED-FORTRAN loads (E-generation).
        /// A 2026-08-27 run on a DIFFERENT pack (BIGDISK0-L-DOMS) measured
        ///     SET-T-T,,6  ->  "THIS TERMINAL TYPE IS UNKNOWN / TERMINAL TYPE?"
        /// i.e. VT100=6 was NOT in the E09 table LED-FORTRAN reads (type 6 IS in the G06 table
        /// that LINKER-B01/BM-FILERE use, so it is table-specific, not a VT100-wide fact). This
        /// re-measures it on the current pack rather than assuming. nd500x "works" here because
        /// it emulates the terminal and does not consult a real DDBTABLES entry at all.
        /// The marker is the same "LED:" editor prompt the ,,93 fixture reaches; if type 6 is
        /// missing the run will NOT reach it and the transcript is the deliverable.
        /// </summary>
        [Test, Explicit("Ronny's set-t-t,,6 LED-FORTRAN VT100 check; needs the DOMS pack")]
        public void Nd500_LedFortran_Tt6_UnderRealSintran_RealCpu_Capture()
        {
            RunDomainUnderRealSintran(
                "led-fortran-a01", "LED:", "LEDFORTRAN-TT6",
                new[]
                {
                    "set-terminal-type,,6",
                    // Same file-as-segment (ledwork) step the ,,93 fixture needs, so a type
                    // failure is isolated from the NO SUCH PAGE that a missing ledwork causes.
                    "create-file (scratch)ledwork:data,20",
                },
                monitorCommands: new[]
                {
                    "open-file (scratch)ledwork:data,100,wx",
                    "list-open-files",
                });
        }

        // ─────────────────────────────────────────────────────────────────────
        // THE REST OF THE CORPUS, on the same real-SINTRAN path.
        //
        // Order and reasoning are taken from docs\ND500-ALL-PROGRAMS-PLAN-2026-08-26.md
        // section 4 step 3, which ranked them off a MEASURED MON census rather than off
        // which program looked interesting:
        //
        //   CONVERT-DOM-A03  69 MON sites, 43 distinct, 513B x14 - the heaviest user of the
        //                    callg family in the whole corpus, so the strongest test of the
        //                    ND500 DMEMRD/DMEMWR work (commits 873193516 / 353062c93).
        //   CAT-CAT5-B06     45 sites, 31 distinct, ZERO callg - no 511B/512B/513B/514B at
        //                    all. This is the CONTROL: it exercises the copy path without the
        //                    XMSG family, so if it passes and CONVERT fails, the fault is in
        //                    the callg family and nowhere else.
        //   PLANC-500-G00 /  the compile-link-run chain, which already has byte-exact oracles
        //   NC-A06           recorded (nd500-apps skill), so success is checkable by hash.
        //   AUTOMAKE-500-C00 and CODE-COVERAGE are cheap additions on the same path: both are
        //                    short (13,705 and 11,017 instructions under nd500x) and both reach
        //                    an interactive prompt, so they measure the loader and the MON
        //                    round-trip without needing a long run.
        //
        // EVERY MARKER BELOW WAS MEASURED, NOT GUESSED (2026-08-27, nd500x, 25 s cap). Running
        // the six programs and reading the region between their own "placed" and "program
        // exited" lines gives the exact banner text:
        //
        //   CONVERT-DOM-A03   "- Convert Domain, Version A03            January 24,  1989"
        //   CAT-CAT5-B06      "CAT-500 - Version B06 - 1988-01-05"
        //   PLANC-500-G00     "- ND-500 PLANC COMPILER - JUNE 9, 1986   VERSION G"
        //   NC-A06            "Norsk Data C - Version: A06 - 1989-01-10"
        //   AUTOMAKE-500-C00  "ND-500 - AUTOMAKE - Version C00  April 27, 1987"
        //   CODE-COVERAGE     "Welcome to the code-coverage analyzer, version of DECEMBER 3, 1986"
        //
        // A marker taken from a userguide instead would have been wrong twice over: the guides
        // quote the HELP text ("ND CONVERT-DOM") and the DISASSEMBLED string ("PLANC COMPILER -
        // VERSION G", with no "ND-500" prefix and different spacing), and neither is what the
        // program actually writes to the terminal.
        //
        // The markers are kept SHORT and free of run-varying text (dates, spacing runs) so a
        // column-wrapped console cannot break the match. They are also chosen so that none of
        // them appears in the echo of the "run" command itself - RunUntilAnyInstrumented only
        // searches from the point RUN was typed, but a marker containing the domain name would
        // still be a trap the day someone reorders the dialogue.
        //
        // ALL SIX ARE ON BIGDISK0-L-DOMS.IMG (verified with ndfs 2026-08-27, sizes and page
        // counts read out of the pack's own object file). Setup picks that pack from the test
        // NAME containing "UnderRealSintran", so these names must keep that substring.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// CONVERT-DOM-A03 under real SINTRAN - the heaviest callg-family user in the corpus.
        /// </summary>
        [Test]
        public void Nd500_ConvertDom_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("convert-dom-a03", "Convert Domain, Version A03", "CONVERTDOM",
                   // WAIT ON THE PROMPT, NOT THE BANNER. Started bare, CONVERT-DOM-A03 is
                   // INTERACTIVE and prompts "CONV:"; it prints its banner only AFTER it has
                   // been given a command. Waiting for the banner therefore waits for something
                   // that cannot arrive until we have typed - and the bare CR the prod sends is
                   // an ANSWER, not a nudge. Documented in the nd500-apps skill from the vendor
                   // manual: bare = interactive, prompt "CONV:", commands CONVERT-DOMAIN, EXIT
                   // and HELP only.
                   inputs: new[]
                   {
                       // MEASURED 2026-09-01 - and it corrects the documented prompt. The program
                       // parks on a terminal read (MON 1B) BEFORE printing anything at all. Send
                       // it one line and it answers:
                       //     - Convert Domain, Version A03            January 24, 1989
                       //     - CONV entered:      Date: September 1, 1998  Time: 01:38
                       //      Source domain:
                       // So the prompt it actually reaches is "Source domain:", not the "CONV:"
                       // the nd500-apps skill quotes from the manual, and the banner is printed
                       // AFTER the first read rather than before it.
                       "help",
                       // Answered at "Source domain:", so the program replies
                       //     --> No source domain found with this name <--
                       // and prompts again. That is a CORRECT answer to a name that does not
                       // exist, not a failure - it is kept because it proves the program is
                       // still reading and still validating, rather than parked.
                       "exit",
                   });

        /// <summary>
        /// CAT-CAT5-B06 under real SINTRAN - the control for CONVERT-DOM: same copy path, no
        /// callg family at all.
        /// </summary>
        [Test]
        public void Nd500_CatCat5_UnderRealSintran_RealCpu_Capture()
            // B10 (2026-09-26): the "stall at Cat-500:" was this test giving the program nothing to
            // read - CAT-500 prints its prompt and parks on a MON 1B read of device 1. Fed EXIT once
            // parked, it prints "program CAT_COMPILER terminated" and returns to N500: (measured
            // 2026-09-09 in the pseudo-command probe below). The marker verdict alone could not say
            // "waiting for us" from "hung"; now the run has to reach MON 0B to count.
            // PACED ON THE PROMPT TEXT, not on the MON 1B park: CAT-500 reads its command line with
            // MON 503B DVINST (device 0, the command buffer - userguide), so IsParkedOnInput never
            // fires for it (measured 2026-09-26: "session stopped before line 1 - the CPU is not
            // parked on a terminal read"), while the runner's own trailing `exit` DID reach
            // Cat-500: and ended it: "program CAT_COMPILER terminated", back at N500:.
            => RunDomainUnderRealSintran("cat-cat5-b06", "CAT-500 - Version B06", "CATCAT5",
                   sessionInputs: new[] { "EXIT" }, sessionPrompt: "Cat-500:",
                   sessionPacedOnPromptText: true);

        /// <summary>
        /// T1.6 - CONVERT-DOM doing its REAL job: convert an old-format domain to a :DOM.
        ///
        /// THE BLOCKER AND THE UNBLOCK (2026-09-09). CONVERT-DOMAIN converts an old-format domain
        /// (:PSEG+:DSEG+:LINK + a DESCRIPTION-FILE:DESC entry) into a :DOM (ND Linker manual App. F).
        /// The normal boot pack has NO complete old-format domain (every :LINK is empty). But
        /// ND/HDD/HD00_imaged.img DOMAIN-USER has 7 complete convertible domains + a real DESC.
        /// Smallest is WP-DUMMY-ENCRYPT (PSEG 71/DSEG 1029/LINK 2113). Staged onto a scratch copy of
        /// the boot pack with ndfs-py: BIGDISK0-L-CONVDOM.IMG carries WP-DUMMY-ENCRYPT's three files
        /// plus HD00's whole DESCRIPTION-FILE:DESC under DOMAIN-USER (CONVERT-DOM-A03 itself is on the
        /// pack under SYSTEM/FLOPPY-USER, so the tool and the source now share one bootable pack).
        ///
        /// FIRST EMPIRICAL PROBE - the transcript is the measurement. The source is under DOMAIN-USER,
        /// so it is referenced (DOMAIN-USER)WP-DUMMY-ENCRYPT. CONVERT-DOM-A03 run bare parks on a read
        /// before printing, then acts as the CONV: command processor, so the whole one-shot command
        /// CONVERT-DOMAIN "<dest>" <source> N Y is sent on the first line (params on one line = one-shot
        /// per the vendor manual). Expected success: ">> Finished <<" and a WP-DUMMY-ENCRYPT-DOM:DOM.
        /// UNKNOWNS this run answers: whether the copied DESC (HD00's, "definitions valid for the source
        /// user - must be corrected" per System Supervisor p.123) lets CONVERT-DOM find the source, and
        /// the exact prompt flow. If the DESC is rejected, the error names the correction needed.
        /// Run: RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-CONVDOM.IMG.
        /// </summary>
        [Test, Explicit("T1.6 real conversion; needs the staged CONVDOM pack and RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-CONVDOM.IMG")]
        public void Nd500_ConvertDom_ConvertWpDummy_UnderRealSintran_RealCpu_Probe()
        {
            // A03's measured flow is per-prompt: the first line triggers the banner and lands at
            // "Source domain:", then source/dest/N/Y. SOURCE = a domain the Linkage-Loader COPY-DOMAIN
            // properly REGISTERED on SYSTEM (correct DESC entry). ENV-parameterised so it can convert
            // whichever registered domain: CONVDOM_CONVERT_SOURCE, CONVDOM_CONVERT_DEST (<=16 chars).
            // Run against the exported registered pack (RETROCORE_BIGDISK0L_DOMS=...-CONVDOM-REG*.IMG).
            string src = Environment.GetEnvironmentVariable("CONVDOM_CONVERT_SOURCE") ?? "WPD-COPY";
            string dst = Environment.GetEnvironmentVariable("CONVDOM_CONVERT_DEST") ?? "WPD-CONV";
            // EXPERIMENT (pre-create the output file via REAL SINTRAN @CREATE-FILE before convert):
            // CONVDOM_PRECREATE = one or more '|'-separated SINTRAN console lines typed at "@" BEFORE
            // the domain is placed/run (e.g. "CREATE-FILE WPD-CONV:DOM,0" for empty-indexed, or
            // "CREATE-FILE WPD-CONV:DOM,128" for a 128-page contiguous/backed file). Tests whether an
            // already-existing output changes convert's seg9 grow-decline. Unset = original behaviour.
            string _preCreate = Environment.GetEnvironmentVariable("CONVDOM_PRECREATE");
            string[]? _prePlace = string.IsNullOrEmpty(_preCreate) ? null : _preCreate.Split('|');
            // CONVDOM_CONVERT_EXPORT=<new image path>: write the pack out AS THE GUEST LEFT IT after the
            // convert, so the produced :DOM can be pulled off the image and byte-compared against the
            // nd500x golden. In a finally because the one-shot command-line form prints no banner, so
            // the RUN-marker assertion below throws even when the convert itself finished.
            string _convExport = Environment.GetEnvironmentVariable("CONVDOM_CONVERT_EXPORT");
            try
            {
            // MARKER = the convert's own completion line. With its parameters on the command line
            // CONVERT-DOM-A03 prints NO banner ("Convert Domain, Version A03" belongs to the interactive
            // CONV: shell), so waiting for the banner made this probe report "fell back to N500:" on a
            // run that had converted correctly. MEASURED 2026-09-18: console shows ">> Finished <<"
            // then "N500:", and the produced :DOM is byte-identical to the nd500x golden.
            RunDomainUnderRealSintran("convert-dom-a03", ">> Finished <<", "CONVDOM-WP",
                   prePlaceCommands: _prePlace,
                   // COMMAND-LINE (one-shot) form per teammate disasm of handler 0x8000BFE: the
                   // convert reads ALL params from the command line, DEST first (quoted = new :DOM),
                   // then SOURCE, then optional linked/progress/force - and when params are on the
                   // command line the shell is NOT used. MEASURED 2026-09-11: the convert reads the
                   // whole line via INBT from device 0, so the tokens must be in this order.
                   // CONVDOM_CONVERT_CMDLINE overrides the whole line so forms can be tried without a
                   // rebuild; default is the teammate's nd500x-verified 2-param form (dest, source).
                   // MEASURED 2026-09-11 on the real-SINTRAN lane, CONFIRMED by the output OPENname:
                   // when the DOM runs with params on its command line it reads them DIRECTLY, with NO
                   // "CONVERT-DOMAIN" verb (that verb is only the interactive ND-SHELL's). Order is
                   // DEST first, SOURCE second: `<dest> <source>`. Proof: `LED-CONV LED-B03` opens
                   // OPENname="(PACK-ONE:SYSTEM)LED-CONV:DOM;1" (correct); prepending the verb made the
                   // program take "CONVERT-DOMAIN" itself as the dest. Quote <dest> only to refuse
                   // overwrite. CONVDOM_CONVERT_CMDLINE overrides the whole line.
                   //
                   // NOTE (2026-09-11): an attempt to force the interactive CONV: drive via
                   // inputs=[""] + a CONVERT-DOMAIN session BACKFIRED - the RUN marker timed out
                   // (index -1) so the POST-MARKER session never ran, and the empty prod delivered
                   // nothing. Reverted to the one-shot device-0 form below, which reaches the file
                   // layer ~60% of boots (the other ~40% is the banner-vs-command race documented
                   // above). Making this deterministic needs the RUN marker / prod-loop ordering
                   // reworked in RunDomainUnderRealSintran - not a probe-only change.
                   inputs: new[] { Environment.GetEnvironmentVariable("CONVDOM_CONVERT_CMDLINE")
                                   ?? (dst + " " + src) },
                   sessionInputs: new[] { "EXIT" },
                   typeAheadInputsAfterRun: true);
            }
            finally
            {
                if (!string.IsNullOrEmpty(_convExport)) ExportPack(_convExport);
            }
        }

        /// <summary>
        /// PLANC-500-G00 under real SINTRAN. Its entry point is 0x0800065C, NOT 0x08000004 -
        /// one of the two programs in the corpus whose entry is not at the segment start, so it
        /// also tests that the loader takes the entry from the DOM header rather than assuming.
        /// </summary>
        [Test]
        public void Nd500_Planc500_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("planc-500-g00", "PLANC COMPILER", "PLANC500");

        /// <summary>
        /// NC-A06 under real SINTRAN. NOTE: NC calls MON 422B (GSWSP), the same call that stops
        /// CPU-STAT's runtime init on an L-version pack - so a stop on 1013B "illegal monitor
        /// call number" here is the KNOWN 422B blocker and not a new finding.
        /// </summary>
        [Test]
        public void Nd500_NcA06_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("nc-a06", "Norsk Data C - Version", "NCA06");

        /// <summary>
        /// NC-A06 REAL COMPILE (Track 1 T1.1/T1.2): drive the NC compiler on a real C source so
        /// "green" means "it compiles", not "it printed a banner". MEASURED WORKING RECIPE (2026-09-08):
        ///   1. Pre-stage the pack RETROCORE_BIGDISK0L_DOMS with (SYSTEM)A:C (nd500x sample
        ///      "int x;main(){ x = 1;}") plus EMPTY (SYSTEM)A:NRF and (SYSTEM)A:LIST - SINTRAN never
        ///      creates on an unquoted open-for-write (056B), so the outputs MUST pre-exist. Stage
        ///      with ndtool.exe --put into a scratch pack copy (e.g. BIGDISK0-L-NCTEST.IMG).
        ///   2. Drive NC INTERACTIVELY: a leading CR (switches NC's input from device 0, the command
        ///      buffer, to device 1, the terminal - without it NC swallows the command), then bare
        ///      "COMPILE" and the BARE name "A" for each of source/list/object on its own line. NC
        ///      appends :C/:LIST/:NRF itself (typing A:C would double it). See NDInsight NC-A06 docs.
        /// RESULT: NC prompts source/list/object, compiles (preprocessing/syntax/semantic ok), opens
        /// A:LIST (MON 50B, file 101B) and writes it, then hits the same codegen page-fault nd500x
        /// stops on (~1.5M instr) - nd500x never produces a verified object either. So "reaches
        /// codegen" is the T1.1/T1.2 bar today. Needs the NCTEST pack; [Explicit] so the normal
        /// suite does not boot it. Run: RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-NCTEST.IMG.
        /// </summary>
        [Test, Explicit("Needs a pack pre-staged with (SYSTEM)A:C + empty A:NRF/A:LIST and RETROCORE_BIGDISK0L_DOMS pointing at it")]
        public void Nd500_NcA06_CompileA_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("nc-a06", "Norsk Data C - Version", "NCA06COMPILE",
                // INTERACTIVE form (NDInsight worked example NC-C-COMPILE-AND-LINK-PATH). The one-line
                // "COMPILE A,A,A" reaches NC's NC: prompt (leading CR switches to device 1) but its
                // comma parser still leaves list+object EMPTY -> "" AMBIGUOUS. So drive the prompts:
                // leading CR, bare "COMPILE" (NC then prompts source/list/object), then the BARE name
                // "A" for each on its own line - NC appends :C/:LIST/:NRF. Outputs A:NRF/A:LIST
                // pre-created (SINTRAN never creates on an unquoted write-open).
                sessionInputs: new[] { "", "COMPILE", "A", "A", "A", "EXIT" },
                // NC prints "NC:" as its command prompt (MEASURED: "NC: exit" echoed in run 1). It
                // does not WAIT-park on the read like the loader, so wait for the prompt TEXT and
                // type-ahead the command into the serial buffer for NC's read to drain. EXIT after
                // the compile so NC leaves to N500: cleanly (else the post-session commands hit
                // NC's prompt as "no such command").
                sessionPrompt: "NC:", sessionWaitForPromptText: true);

        /// <summary>
        /// T1.1 - NC-A06 compile with its code-generator passes defined as STANDARD DOMAINS first.
        ///
        /// WHY (measured 2026-09-18, run nca06-after-fix): NC hands codegen over with MON 317B UECOM
        /// "CAT-CAT5-B" (and later "NC-A"). The very next MON call is SINTRAN's command decoder doing
        /// MON 50B OPEN with default type PROG (text at A = "PROG'", then "DATA") at P=0x52A4, then
        /// ERMSG 057 = AMBIGUOUS FILE NAME. So the UECOM string is decoded at SINTRAN COMMAND level,
        /// where an unknown name falls back to a :PROG file lookup - it never reaches the ND-500
        /// monitor's domain lookup.
        ///
        /// SINTRAN III Reference Manual (ND-60.128.5) DEFINE-STANDARD-DOMAIN: it enters the domain
        /// "in the reentrant subsystem table, which means that it may be started without going
        /// through the ND-500 monitor"; rule 1: issuing the standard domain name, or an unambiguous
        /// abbreviation, as a COMMAND starts the domain. The ND-5000 ES System Administrator Guide
        /// says standard domains are (re)loaded after every cold start from EXTRA-HENT - a step our
        /// fresh boot never performs. So this fixture performs it at N500: before NC runs, with the
        /// exact names NC sends. Rule 3: SYSTEM only (we are SYSTEM).
        /// Run: RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-NCTEST.IMG.
        /// </summary>
        [Test, Explicit("Needs the NCTEST pack (see Nd500_NcA06_CompileA_UnderRealSintran_RealCpu_Capture)")]
        public void Nd500_NcA06_CompileA_WithStandardDomains_UnderRealSintran_RealCpu_Capture()
        {
            // MEASURED 2026-09-18 (run nca06-stddom): with the two standard domains defined NC runs
            // preprocessing / syntax / semantic / CODE GENERATION all "ok" and exits to SINTRAN -
            // the first time code generation completes on this lane. NCA06_EXPORT=<image path>
            // writes the pack out afterwards so the produced (SYSTEM)A:NRF can be read off it.
            string export = Environment.GetEnvironmentVariable("NCA06_EXPORT");
            try
            {
                RunDomainUnderRealSintran("nc-a06", "Norsk Data C - Version", "NCA06STDDOM",
                    monitorCommands: new[]
                    {
                        "define-standard-domain CAT-CAT5-B,CAT-CAT5-B06",
                        "define-standard-domain NC-A,NC-A06",
                        "list-standard-domains",
                    },
                    sessionInputs: new[] { "", "COMPILE", "A", "A", "A", "EXIT" },
                    sessionPrompt: "NC:", sessionWaitForPromptText: true);
            }
            finally
            {
                if (!string.IsNullOrEmpty(export)) ExportPack(export);
            }
        }

        /// <summary>
        /// AUTOMAKE-500-C00 under real SINTRAN. Entry 0x08001305, short run, reaches "Auto:".
        /// </summary>
        /// <summary>
        /// PROBE (2026-09-09): how does this J04 monitor resolve NC-A06's code-generator handoff?
        /// NC hands codegen to SINTRAN with MON 317B UECOM "CAT-CAT5-B" (then "NC-A" for its own
        /// second pass) - decoded in the MON trail as UECOMcmd= and confirmed byte-for-byte by the
        /// DMEMRD text dump. Under real SINTRAN the console answered '"" / AMBIGUOUS FILE NAME'.
        /// ND-60.136.04A 8.1.2: inside the monitor a bare name is a pseudo-command - basic
        /// commands, standard domains, the user's domains, SYSTEM's domains, then a MACRO FILE
        /// lookup (which is where a SINTRAN file error can come from). The NCTEST pack's
        /// DESCRIPTION-FILE defines only LED-B03/SCRATCH-DOMAIN/SCRATCH-SEG-01, while
        /// PLACE-DOMAIN nc-a06 still works - so this monitor finds :DOM files for PLACE-DOMAIN.
        /// This probe types the variants at N500: and lets the monitor answer for each:
        /// the exact string NC sends, the full :DOM name, an explicit RECOVER-DOMAIN, and
        /// LIST-DOMAIN. Then the normal NC place/run follows (no compile) so the run stays short.
        /// NAME MATTERS: the runner mounts RETROCORE_BIGDISK0L_DOMS only for tests whose name contains
        /// "UnderRealSintran" - the first version of this probe lacked it and booted the base pack.
        /// </summary>
        [Test, Explicit("Probe: needs RETROCORE_BIGDISK0L_DOMS=BIGDISK0-L-NCTEST.IMG")]
        public void Nd500_MonitorPseudoCommandCatCat5_UnderRealSintran_RealCpu_Probe()
            => RunDomainUnderRealSintran("nc-a06", "Norsk Data C - Version", "N500PSEUDOCMD",
                // RUN 1 (2026-09-09 13:40): "list-domain" PROMPTS ("Domain name:") and ate the next
                // line as its parameter - which resolved it: "cat-cat5-b" -> FILE 47
                // (PACK-ONE:SYSTEM)CAT-CAT5-B06:DOM. Then bare "cat-cat5-b06" RAN CAT-500 ("CAT-500 -
                // Version B06 - 1988-01-05", prompt "Cat-500:") and took "exit" cleanly ("program
                // CAT_COMPILER terminated"). So implicit RECOVER-DOMAIN works with the full name.
                // RUN 2 asks the two things still open: the ABBREVIATION NC actually sends, at the
                // SINTRAN "@" level (prePlaceCommands) and at "N500:" (with an "exit" for CAT).
                prePlaceCommands: new[] { "cat-cat5-b" },
                monitorCommands: new[]
                {
                    "cat-cat5-b",
                    "exit",
                },
                sessionInputs: new[] { "", "EXIT" },
                sessionPrompt: "NC:", sessionWaitForPromptText: true);

        [Test]
        public void Nd500_Automake_UnderRealSintran_RealCpu_Capture()
            // B9 (2026-09-26): AUTOMAKE prints its banner and parks on a MON 1B read with no prompt
            // text (measured: P=0x0800CA38 on MON 1B after the banner) - the test never typed, so
            // "banner only" was the harness, not the program. EXIT is what the octobus runner feeds
            // it (RETROCORE_ND5000_RUN_INPUT='EXIT'). No prompt text to wait for, so the session
            // paces on the WAIT-park.
            => RunDomainUnderRealSintran("automake-500-c00", "AUTOMAKE - Version C00", "AUTOMAKE",
                   sessionInputs: new[] { "EXIT" });

        /// <summary>
        /// CODE-COVERAGE under real SINTRAN. Entry 0x08001CA9, the deepest non-zero entry in the
        /// corpus, and it prints a multi-line welcome before its first prompt.
        /// </summary>
        [Test]
        public void Nd500_CodeCoverage_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("code-coverage", "code-coverage analyzer", "CODECOVERAGE");

        // ─────────────────────────────────────────────────────────────────────
        // THE REST OF THE CORPUS. These five DOMs were not on any pack here - they were
        // written into BIGDISK0-L-ALLDOMS.IMG from the preserved bundle
        // NDInsight/SINTRAN/ND500-APPS/<PROGRAM>/files/ and VERIFIED BY READING
        // THEM BACK OUT of the saved image (exact byte counts, prefix-identical to the host
        // files). Writing a file and then trusting the in-memory object is how a pack that
        // never actually got the file still looks correct.
        //
        // BANNERS MEASURED 2026-08-27 under nd500x, reading only the region between each
        // program's own "placed" and "program exited" lines:
        //
        //   LED-NEW           full-screen editor; prompt "LED:" plus a status bar "Main"
        //   LINKER-B01        "- ND LINKER, Version B01            10. January   1989"
        //   TEST-REAL         "Give real as ASCII string:"
        //   FILE-COMPARE      "---   ND FILE-COMPARE, vers. ND-10603B   SEPTEMBER 10, 1985   ---"
        //   BM-FILERE-B02     clears the screen and prints NOTHING before it stops
        //
        // Two of these are structurally different from everything above and are worth having
        // for exactly that reason:
        //   LINKER-B01     entry 0xB0013B41 = SEGMENT 22.
        //   BM-FILERE-B02  the only MULTI-SEGMENT DOM (DATA seg 1, PROG seg 2) and the only
        //                  MON 347B user in the corpus; entry 0x1000A2DC = segment 2.
        // Twelve of fourteen programs are one segment with PROG at 0x08000000, so a loader
        // that assumes that works on twelve and silently mis-places these two.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// LED-NEW - the full-screen ND-500 editor, 538,729 instructions under nd500x.
        /// </summary>
        /// <remarks>
        /// The heaviest program in the corpus by instruction count, and the only one whose
        /// output is almost entirely terminal escape sequences - it paints a screen rather than
        /// printing lines. The marker is its command prompt, which is the one piece of plain
        /// text it emits early.
        /// </remarks>
        [Test]
        public void Nd500_LedNew_UnderRealSintran_RealCpu_Capture()
        {
            // SET-TERMINAL-TYPE WORKS - MEASURED 2026-08-27, and it is the whole fix.
            //
            // Before it, LED printed the entire SINTRAN terminal-type table and stopped at
            // "Terminal type ", and the harness's bare CR answered that with an empty string:
            //     THIS TERMINAL TYPE IS UNKNOWN
            //     TERMINAL TYPE?
            // three times over, once per prod. After it the table does not appear ANYWHERE in the
            // run - not once in 26,692 lines - so LED's MON 16B MGTTY enquiry is being answered
            // and it never asks. 93 = Tandberg TDV 2200/9S ND-NOTIS, taken from the table LED
            // itself printed rather than from a manual. The setting is PER TERMINAL, so it has to
            // be run in this session and cannot be assumed from the pack.
            //
            // NO TYPED FALLBACK, DELIBERATELY - and it was removed after being measured, not
            // reasoned away. The first version of this test also passed "93" as the prod input in
            // case LED asked anyway. With the type question gone, LED instead parks on MON 1B
            // PRINTING NO PROMPT AT ALL, so the "93" was typed into its first real command line
            // and LED answered "NO SUCH PAGE" - it read 93 as a page reference. That is the exact
            // mistake the prod is supposed to prevent: an answer aimed at one question landing in
            // another. A bare CR is the honest probe here, because what LED wants on that line is
            // NOT established - it prints nothing to say.
            // [D] "NO SUCH PAGE" is attributed to LED rather than SINTRAN because it arrives
            // after LED's own screen-paint escape sequence and before the N500: prompt returns.
            // That is placement, not proof, and it is not marked [V].
            //
            // THE MARKER IS "LED:", THE COMMAND PROMPT - RETIRED "PL10" ON 2026-09-02. PL10 is
            // part of the screen-INIT escape sequence LED sends first
            //     ESC[30;7;80l ESC[62;62h PL10 PL20 PL30 PL40 ESC[1;1H
            // and proves only that the program produced OUTPUT. That is the same class of
            // placeholder BM-FILERE passed on for weeks while measuring nothing. The measured run
            // of 2026-09-01 13:42 (D:\sintran-boot-capture-lednew-realsintran.txt, WITH the
            // create-file/open-file steps below) shows what follows that init:
            //     ESC[1;7mMain  ...  ESC[1;1HLED:  ...  ESC[2;1HAugust 24, 1988.
            // then the program took "exit" and printed "<Exit LED Editor>". "LED:" is the editor
            // sitting at its own command prompt waiting for a command - that is what RAN means
            // here, and it is the marker the LED-B03 TT93/TT6 fixtures already use. The earlier
            // note that the prompt "never appears at all" was written against an older run; the
            // 2026-09-01 capture shows it, taken from the recorded output and not from a manual.
            RunDomainUnderRealSintran(
                "led-new", "LED:", "LEDNEW",
                new[]
                {
                    "set-terminal-type,,93",
                    // A FILE FOR THE "FILE AS SEGMENT" ATTRIBUTE - the same step that made
                    // LED-B03 run to completion. Without it this program paints its screen
                    // and dies on NO SUCH PAGE, measured 2026-09-01. (SCRATCH) because on
                    // the L packs SYSTEM quota is exactly full; 20 pages given explicitly
                    // because CREATE-FILE prompts for the count and a prompting SINTRAN
                    // command eats the next scripted line as its answer.
                    "create-file (scratch)ledwork:data,20",
                },
                monitorCommands: new[]
                {
                    // 100B = 64 decimal, the bottom of the connect range and the number
                    // FSCNT asks for first. The :DATA type is mandatory - without it
                    // OPEN-FILE answers NO SUCH FILE NAME.
                    "open-file (scratch)ledwork:data,100,wx",
                    "list-open-files",
                });
        }

        /// <summary>
        /// TWO USERS, ONE PROGRAM: LED-NEW runs on terminal 1, then a second user logs in on
        /// TERM 5 and starts <c>nd led-new</c> as well.
        /// </summary>
        /// <remarks>
        /// REPORTED LIVE by Ronny 2026-09-19 on the macro CPU (3022 lane): the first LED keeps
        /// working and the SECOND start answers, every time,
        ///     INSTRUCTION SEQUENCE ERROR at program address: 1 6324B
        /// SINTRAN's error log says process number 2, Trapping P = Restart P = 1000006324B
        /// (0x08000CD4), trap number 35, and it hits whoever is process 2 - it happened to
        /// (SYSTEM)TERMINAL-49 and to (RONNY)TERMINAL-49 alike. In LED-NEW 0x08000CD3 is an ENTD
        /// and 0x08000CD4 the instruction after it; Entd.cs raises ISE either for "no call in
        /// progress" or for a non-zero argument count, and BOTH of those are single CPU-wide
        /// fields that no process save/restore touches. Which one fired is what this test is for:
        /// the trap table at the end of the run prints the description string.
        ///
        /// No single-user fixture can see this: every other test in this file has exactly one
        /// ND-500 user process.
        ///
        /// HOW THE SECOND TERMINAL IS DRIVEN. TERM 5/6/7 are virtual console slots;
        /// ConnectionManager.SwitchConsole picks which one keys go to and whose output reaches
        /// OnActiveConsoleOutput (= this harness's console capture). The first LED needs no keys
        /// while it sits at "LED:", so switching away from it loses nothing. The action switches
        /// back to slot 0 before it returns, because the shared runner types its "exit" there.
        /// </remarks>
        [Test, Explicit("two-user LED-NEW; needs the DOMS pack; ~8-min run")]
        public void Nd500_LedNew_TwoUsers_UnderRealSintran_RealCpu_Probe()
            => RunLedNewUsers(secondUser: true, "LEDNEW-2USERS");

        /// <summary>
        /// THE CONTROL for the two-user test: the same run and the same two "exit" lines at the
        /// first LED, with NO second user. If this one does not answer either, the liveness check
        /// itself is wrong and the two-user verdict means nothing.
        /// </summary>
        [Test, Explicit("one-user control for the two-user LED-NEW test; needs the DOMS pack")]
        public void Nd500_LedNew_OneUserControl_UnderRealSintran_RealCpu_Probe()
            => RunLedNewUsers(secondUser: false, "LEDNEW-1USER");

        /// <summary>Words of the loaded process's DATA memory, read without raising faults.</summary>
        private string Nd500DataProbe(string label, params uint[] addresses)
        {
            var sb = new System.Text.StringBuilder(
                $"[{label}] B=0x{_nd500cpu?.regs.B:X8} PC=0x{_nd500cpu?.regs.PC:X8}");
            for (int i = 0; _nd500cpu != null && i < addresses.Length; i++)
            {
                uint a = addresses[i];
                sb.Append(_nd500cpu.TryTranslateDataForInspection(a, out uint pa)
                    ? $" | [0x{a:X8}]=0x{_nd500cpu.ReadPhysicalWord32ForInspection(pa & ~3u):X8}"
                    : $" | [0x{a:X8}]=unmapped");
            }
            return sb.ToString();
        }

        private void RunLedNewUsers(bool secondUser, string tag)
        {
            RunDomainUnderRealSintran(
                "led-new", "LED:", tag,
                new[]
                {
                    "set-terminal-type,,93",
                    "create-file (scratch)ledwork:data,20",
                },
                monitorCommands: new[]
                {
                    "open-file (scratch)ledwork:data,100,wx",
                    "list-open-files",
                },
                sessionAction: () =>
                {
                    var cm = _machine.ConnectionManager;
                    Flush($"[2USERS] console slots={cm.ConsoleSlotCount} active={cm.ActiveConsoleIndex}");
                    Flush(Nd500StateLine("2USERS: first LED at its prompt"));
                    if (!secondUser)
                        Flush("[2USERS] CONTROL RUN - no second user is started");
                    if (secondUser && !cm.SwitchConsole(1))
                    {
                        Flush("[2USERS] no second console slot - cannot run the second user");
                        return;
                    }

                    void Keys(string text, bool enter = true)
                    {
                        for (int i = 0; i < text.Length; i++)
                            cm.SendKeyToActiveConsole(text[i]);
                        if (enter) cm.SendKeyToActiveConsole('\r');
                    }

                    if (secondUser) try
                    {
                        int at = ConsoleLength();
                        cm.SendKeyToActiveConsole(ESC);
                        Flush($"[2USERS] ESC on slot 1 -> ENTER: {RunUntilAny(at, 60_000, "ENTER") >= 0}");
                        at = ConsoleLength();
                        // RETROCORE_LED_SECOND_USER picks the second login (default system). Ronny's
                        // live report had two DIFFERENT users, RONNY and SYSTEM.
                        string secondName = Environment.GetEnvironmentVariable("RETROCORE_LED_SECOND_USER");
                        if (string.IsNullOrEmpty(secondName)) secondName = "system";
                        Keys(secondName);
                        Flush($"[2USERS] user '{secondName}' -> PASSWORD: {RunUntilAny(at, 60_000, "PASSWORD") >= 0}");
                        at = ConsoleLength();
                        Keys("");
                        Flush($"[2USERS] password -> @: {RunUntilAny(at, 60_000, "@") >= 0}");

                        at = ConsoleLength();
                        Keys("nd led-new");
                        // Run 1 (2026-09-19) matched none of these for 600 s: LED's question is
                        // spelled "What is your terminal type?" - lower case - and the markers were
                        // not. A marker that cannot match reads exactly like "nothing happened".
                        int hit = RunUntilAny(at, 300_000,
                            "INSTRUCTION SEQUENCE ERROR", "LED:", "your terminal type", "physical segment");
                        string[] names = { "INSTRUCTION SEQUENCE ERROR", "LED: prompt", "terminal type question", "Illegal physical segment" };
                        Flush($"[2USERS] second 'nd led-new' -> {(hit < 0 ? "NOTHING in 300 s" : names[hit])}");
                        if (hit == 2)
                        {
                            at = ConsoleLength();
                            Keys("93");
                            hit = RunUntilAny(at, 300_000, "INSTRUCTION SEQUENCE ERROR", "LED:", "physical segment");
                            Flush($"[2USERS] second LED after terminal type 93 -> {(hit < 0 ? "NOTHING in 300 s" : names[hit == 2 ? 3 : hit])}");
                        }
                        Flush(Nd500StateLine("2USERS: after the second start"));
                        string all = ConsoleText();
                        Flush("[2USERS] second terminal transcript:\n" + (all.Length > at ? all.Substring(at) : "(none)"));
                    }
                    finally
                    {
                        cm.SwitchConsole(0);
                    }

                    // THE ACTUAL REPORTED BUG: is the FIRST LED still alive once the second one
                    // runs? Ronny, live, macro CPU on both lanes: the first user's LED hangs, the
                    // second user's works. "LED:" is a file-name prompt, so the first "exit" is
                    // taken as a file name and the second one leaves the editor (measured
                    // 2026-09-18). Output of slot 0 only reaches the capture from here on.
                    {
                        int at0 = ConsoleLength();
                        Type("exit");
                        int r1 = RunUntilAny(at0, 120_000, "No such file", "Exit LED", "N500:");
                        Flush($"[2USERS] FIRST LED, first 'exit' -> {(r1 < 0 ? "NO ANSWER in 120 s - THE FIRST LED IS HUNG" : "answered")}");
                        at0 = ConsoleLength();
                        Type("exit");
                        // Measured in the one-user control 2026-09-19: the FIRST "exit" already
                        // leaves LED for N500:, so this second one leaves the monitor and lands
                        // on SINTRAN's "@".
                        int r2 = RunUntilAny(at0, 120_000, "Exit LED", "N500:", "@");
                        Flush($"[2USERS] FIRST LED, second 'exit' -> {(r2 < 0 ? "NO ANSWER in 120 s - THE FIRST LED IS HUNG" : "answered")}");
                        Flush(Nd500StateLine("2USERS: after typing at the first LED"));
                        Assert.That(r1, Is.GreaterThanOrEqualTo(0),
                            "the FIRST user's LED must still answer once a second user runs LED");
                        // The loop at LED-NEW 0x080318C5..D1 strips parity from the bytes it
                        // just read: index b.0x60, from b.0xD4 up to b.0xE4, through the pointer
                        // at b.-0x30. Run 4 (2026-09-19) sat in it for minutes.
                        {
                            uint b = _nd500cpu?.regs.B ?? 0;
                            Flush(Nd500DataProbe("2USERS: loop cells", b + 0x60, b + 0xD4, b + 0xE4, b - 0x30,
                                0x08000EA0, 0x080012A8));
                        }
                        string all0 = ConsoleText();
                        Flush("[2USERS] first terminal transcript after the second LED started:\n"
                            + (all0.Length > at0 ? all0.Substring(Math.Max(0, at0 - 400)) : "(none)"));
                    }
                });
        }

        /// <summary>
        /// LINKER-B01 under real SINTRAN. Entry 0xB0013B41 - SEGMENT 22, the highest segment
        /// number anything in the corpus uses.
        /// </summary>
        /// <remarks>
        /// Already known to reach its own DDBTABLES message and exit from both floppy and hard
        /// pack, so this test pins that on the corpus pack too. It is also the program whose
        /// zero-length DMEMRD livelock (174,476 identical requests, 10m33s of spin) produced
        /// the fix in 353062c93 - the microcode treats a zero count as normal completion, not
        /// as a malformed request.
        /// </remarks>
        [Test]
        public void Nd500_LinkerB01_UnderRealSintran_RealCpu_Capture()
            // THE DDBTABLES REJECTION IS GONE. Until 2026-09-01 this program answered
            //     Format of found DDBTABLES is not supported by this VTM.
            // three times and exited. That was NOT a CPU, swapper or loader fault: LINKER-B01
            // builds its table name from the template "DDBTABLES-      :VTM" - no generation
            // letter - and carries VTM ver. G03, so it wants a G-generation table, while the
            // pack only ever had DDBTABLES-E09. With DDBTABLES-G06 installed alongside E09 the
            // program starts, reads the table, and prints its full terminal-type menu.
            //
            // WHICH IS WHY IT NEEDS A TYPE NOW. Having got that far it asks
            //     Terminal type 000 is unknown.  ...  What is your terminal type?
            // because nothing set one, and a bare CR just makes it ask again - measured
            // 2026-09-01, six prompts in 13m49s and no marker. 93 is in the menu the program
            // itself printed, so this is its own list deciding the number, not a guess.
            //
            // SET-TERMINAL-TYPE is a SINTRAN command and MUST run before @ND-500, so it goes in
            // prePlaceCommands. Answering the program own prompt instead does not work - that
            // prompt is the fallback reached only after MON 16B MGTTY has already answered
            // nothing. See the terminal-type matrix below for the full reasoning.
            // AND IT NEEDS AN EXIT (2026-09-26). With nothing typed the linker sits at its NDL: prompt
            // and the run ends "NEVER EXITED" on both lanes - the microword lane's "banner only"
            // in PLAN item 7 was this test, not the CPU. Paced on the prompt text like the LinkA
            // fixture (LINKER polls instead of WAIT-parking, so the park-paced default never types).
            => RunDomainUnderRealSintran("linker-b01", "ND LINKER, Version B01", "LINKERB01",
                   new[] { "set-t-t,,93" },
                   sessionInputs: new[] { "EXIT" },
                   sessionPrompt: "NDL", sessionPacedOnPromptText: true);

        /// <summary>
        /// T1.8 - LINKER-B01 doing its job: link the A:NRF that NC-A06 produced into A:DOM.
        ///
        /// Pack: the NC pack exported after a real compile (A:NRF 896 bytes, see
        /// Nd500_NcA06_CompileA_WithStandardDomains_...) plus (SYSTEM)USLIB3/NC-LIB/CAT-LIB:NRF
        /// from the preserved bundle (NDInsight ND500-APPS/_shared/files), public read.
        /// Commands are the bundle's C link recipe (LINKER-B01 userguide, "run-verified C link
        /// path"): OPEN-DOMAIN "A" (quoted = create), LOAD A, SPECIAL-LOAD of the three C runtime
        /// libraries as LIBRARY (only referred entries), CLOSE, EXIT. LINKB01_EXPORT=<path> writes
        /// the pack out so A:DOM can be read off it. Run: RETROCORE_BIGDISK0L_DOMS=<that pack>.
        /// </summary>
        [Test, Explicit("Needs a pack holding A:NRF + USLIB3/NC-LIB/CAT-LIB:NRF, via RETROCORE_BIGDISK0L_DOMS")]
        public void Nd500_LinkerB01_LinkA_UnderRealSintran_RealCpu_Capture()
        {
            string export = Environment.GetEnvironmentVariable("LINKB01_EXPORT");
            // EXPERIMENT (2026-09-22, B4): LINKB01_PRECREATE_PAGES=<n> creates A:DOM with n pages at
            // the SINTRAN level first and opens it unquoted (existing file). The linker READS a page
            // of its output that nothing has written (0xB00242E5, measured on both emulators), and
            // the real swapper answers 22B for a read of a page that is not in the file. With the
            // pages pre-allocated the read hits a real page, which tells whether the REST of the
            // link works. It is a discriminator, not a fix.
            string precreate = Environment.GetEnvironmentVariable("LINKB01_PRECREATE_PAGES");
            bool preCreated = !string.IsNullOrEmpty(precreate);
            // LINKB01_RUN_A=1 (opt-in, 2026-10-05): does the domain this link produces RUN? The pack
            // is mounted from memory, so the A:DOM the linker writes exists only inside this
            // session - it has to be run here, after the linker's EXIT, or exported first. With
            // the variable set: LIST-ENTRIES UNDEFINED is typed just before CLOSE, so an
            // incomplete link is visible on the screen, and once N500: is back the domain is
            // placed and run the way every fixture here does it (place-domain, then run).
            // LINKB01_RTS_ENTRIES=1 (only with LINKB01_RUN_A): also types, before that listing, the
            // four entry lines of the C auto job. CLOSE looks for LINKER-AUTO-FORT:JOB and the pack
            // has no such file (measured: *** WARNING - "LINKER-AUTO-FORT:JOB" No such file name).
            // The lines are the ones in ND-860289-2 (ND Linker User Guide), written as the
            // bundle's LINKER-AUTO-FORT.JOB writes them.
            // LINKB01_AUTO_JOB=1 (only with LINKB01_RUN_A): for a pack that DOES carry
            // (SYSTEM)LINKER-AUTO-FORT:JOB. The session is then only OPEN-DOMAIN, LOAD A and CLOSE;
            // CLOSE runs the job, which loads NC-LIB and CAT-LIB and defines the entries itself.
            // LIST-ENTRIES UNDEFINED and ONE EXIT follow. MEASURED 2026-10-05 on such a pack with
            // the full list: every command the job echoes carries an "NDL(ADV):" prompt, so the
            // prompt-paced session typed both EXIT lines while the job ran; the second one
            // reached N500:, left the monitor, and place-domain/run were typed at SINTRAN's @.
            // All three unset = the fixture as it always was.
            bool runA = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LINKB01_RUN_A"));
            bool rtsEntries = runA && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LINKB01_RTS_ENTRIES"));
            bool autoJob = runA && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LINKB01_AUTO_JOB"));
            string[] WithLinesBeforeClose(string[] lines)
            {
                if (!runA) return lines;
                if (autoJob)
                    return new[] { "SET-ADVANCED-MODE", "OPEN-DOMAIN \"A\"", "LOAD A", "CLOSE", "LIST-ENTRIES UNDEFINED", "EXIT" };
                var all = new System.Collections.Generic.List<string>(lines);
                int close = all.IndexOf("CLOSE");
                if (close < 0) return lines;
                var extra = new System.Collections.Generic.List<string>();
                if (rtsEntries)
                {
                    extra.Add("DEFINE-ENTRY stack-space,400000,d");
                    extra.Add("DEFINE-ENTRY heap-space,400000,d");
                    extra.Add("REFER stack-space,rts_stack_size,d,d");
                    extra.Add("REFER heap-space,rts_heap_size,d,d");
                }
                extra.Add("LIST-ENTRIES UNDEFINED");
                all.InsertRange(close, extra);
                return all.ToArray();
            }
            void RunLinkedA()
            {
                Flush("=====[ LINKB01_RUN_A: place and run the domain the linker just wrote ]=====");
                // Type nothing until the monitor prompt is the LAST thing on the screen: a line
                // typed while the linker or its auto job is still running lands in the wrong reader.
                var settle = System.Diagnostics.Stopwatch.StartNew();
                while (!ConsoleText().TrimEnd().EndsWith("N500:", StringComparison.Ordinal) && settle.ElapsedMilliseconds < 600_000)
                {
                    Pump();
                    PumpYield();
                }
                if (!ConsoleText().TrimEnd().EndsWith("N500:", StringComparison.Ordinal))
                {
                    Flush("[LINKB01_RUN_A] the screen does not end on N500: after 600 s - A is NOT run");
                    return;
                }
                Step("place-domain a", 120_000, "N500:");
                int atRunA = ConsoleLength();
                Flush("=====[ N500: run (a) ]===== (wait: N500:)");
                Type("run");
                // SAME WAIT-THEN-PROD AS THE MAIN RUN ABOVE. MEASURED 2026-10-05: after place-domain
                // + run the C program prints nothing and parks on a MON 1B terminal read; the
                // instrumented wait returned -1 after 9 s, the harness's next command line was
                // typed into that read, and "program A terminated" only arrived after it. So when
                // the CPU is parked on a read, answer it with one bare CR and say so, then wait
                // for the monitor prompt with the plain wait (the instrumented one gives up after
                // 3 s of a parked CPU with no console change).
                int back = RunUntilAnyInstrumented(atRunA, 120_000, "N500:");
                if (back < 0 && IsParkedOnInput())
                {
                    Flush("[LINKB01_RUN_A] parked on a terminal read (MON 1B) after run - sending a bare CR");
                    Type("");
                    back = RunUntilAny(atRunA, 300_000, "N500:");
                }
                string seen = ConsoleText();
                Flush(seen.Length > atRunA ? seen.Substring(atRunA).TrimEnd() : "(no output)");
                Flush($"[LINKB01_RUN_A] after run: N500: {(back == 0 ? "reached" : "NOT reached within 300s")}");
                Flush(Nd500StateLine("LINKB01_RUN_A after run of A"));
            }
            try
            {
                RunDomainUnderRealSintran("linker-b01", "ND LINKER, Version B01", "LINKB01A",
                    // SYSTEM's page quota on the harness pack does not cover 1600 pages (measured:
                    // "NO MORE PAGES AVAILABLE FOR THIS USER"), so raise it first.
                    preCreated
                        ? new[] { "set-t-t,,93", "change-user-entry system,,,40000", $"create-file a:dom,{precreate}" }
                        : new[] { "set-t-t,,93" },
                    sessionInputs: WithLinesBeforeClose(new[]
                    {
                        // SET-ADVANCED-MODE FIRST. SPECIAL-LOAD is an ADVANCED-mode command: every
                        // example in ND-860289-2 (ND Linker User Guide) types it at "NDL(ADV):", and
                        // the manual enters that mode with "NDL: SET-ADVANCED-MODE". MEASURED
                        // 2026-09-18 (run link-a6, ND500_MSGLOG=1): in plain NDL: mode LINKER did not
                        // know the command and tried it as a command FILE - the name SINTRAN read for
                        // the failing MON 50B OPEN was "SPECIAL-LOAD:JOB" (default type JOB), not
                        // USLIB3. That open is the 056 NO SUCH FILE NAME that runs link-a3/a4 saw;
                        // LINKER then rang the bell and handed the line back for editing, with no new
                        // prompt. (The earlier note here blamed USLIB3's missing type; that was wrong.)
                        "SET-ADVANCED-MODE",
                        preCreated ? "OPEN-DOMAIN A" : "OPEN-DOMAIN \"A\"",
                        "LOAD A",
                        // Explicit :NRF kept - harmless, and the manual's own examples write
                        // SPECIAL-LOAD SUB:NRF,TOTAL.
                        "SPECIAL-LOAD USLIB3:NRF,LIBRARY",
                        "SPECIAL-LOAD NC-LIB:NRF,LIBRARY",
                        "SPECIAL-LOAD CAT-LIB:NRF,LIBRARY",
                        // LINKB01_SKIP_LIST=1 drops LIST-ENTRIES. MEASURED 2026-09-23 (run 15, the
                        // first run past NC-LIB): LIST-ENTRIES on three libraries had not returned
                        // a prompt after 1200 s - the ND-500 was still alive, answering 511B/504B
                        // output calls one byte per 26B round trip - so the session timed out before
                        // CLOSE and EXIT and A:DOM was never closed. Skipping it gets to the link.
                        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LINKB01_SKIP_LIST")) ? "LIST-ENTRIES" : "CLOSE",
                        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LINKB01_SKIP_LIST")) ? "CLOSE" : "EXIT",
                        "EXIT",
                    }),
                    // PACED, NOT TYPE-AHEAD. MEASURED 2026-09-18 (run link-a): with all 8 lines queued
                    // at once, LINKER's line editor received OPEN-DOMAIN, LOAD A and the USLIB3 line,
                    // then only "SPECIAL-LOAD NC-LIB,L" - input stopped ~75 characters in (the rest of
                    // the queue was lost) and LINKER waited 45 minutes for the end of that line. So
                    // send one line at a time. The park-paced default does not work either: LINKER
                    // polls instead of WAIT-parking ("session stopped before line 1", run link-a2).
                    // So pace on the prompt text itself. "NDL", not "NDL:": after SET-ADVANCED-MODE
                    // the prompt is "NDL(ADV):", which does not contain "NDL:".
                    sessionPrompt: "NDL", sessionPacedOnPromptText: true,
                    sessionAction: runA ? RunLinkedA : (Action?)null);
            }
            finally
            {
                if (!string.IsNullOrEmpty(export)) ExportPack(export);
            }
        }

        /// <summary>
        /// TEST-REAL under real SINTRAN - a small ASCII-to-real conversion loop.
        /// </summary>
        /// <remarks>
        /// Calls MON 422B (GSWSP), so a stop on 1013B "illegal monitor call number" here is the
        /// KNOWN 422B gap on an L-version pack, not a new finding. Included anyway because it is
        /// cheap (12,445 instructions) and it exercises the floating-point path, which nothing
        /// else in this set does.
        /// </remarks>
        [Test]
        public void Nd500_TestReal_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("test-real", "Give real as ASCII string", "TESTREAL");

        /// <summary>
        /// Runs the domain A that LINKER-B01 produced from A:C (`int x;main(){ x = 1;}`, compiled by
        /// NC-A06 to A:NRF, linked with USLIB3/NC-LIB/CAT-LIB) under real SINTRAN. The program
        /// prints nothing, so the marker is the monitor prompt it returns to; the proof that it RAN
        /// is the `MON 0B ... X5CPU=1` in the ledger, not the marker. Needs a pack that holds the
        /// linked A:DOM registered in SYSTEM's description file (RETROCORE_BIGDISK0L_DOMS). First
        /// produced 2026-09-23 (linker run 17, A:DOM pre-sized on the pack).
        /// </summary>
        [Test, Explicit("Needs a pack holding the linked (SYSTEM)A:DOM, via RETROCORE_BIGDISK0L_DOMS")]
        public void Nd500_LinkedA_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("a", "N500:", "LINKA");

        /// <summary>
        /// FILE-COMPARE under real SINTRAN - the smallest program in the corpus (4,572
        /// instructions) and therefore the fastest end-to-end check of the whole path.
        /// </summary>
        [Test]
        public void Nd500_FileCompare_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran("file-compare", "ND FILE-COMPARE", "FILECOMPARE");

        /// <summary>
        /// BM-FILERE-B02 under real SINTRAN - the multi-segment DOM and the only MON 347B user.
        /// </summary>
        /// <remarks>
        /// <para><b>The marker is deliberately weak, and this test is a CAPTURE</b></para>
        /// Under nd500x this program prints NOTHING before stopping on an unimplemented MON, so
        /// there is no measured banner to wait for and inventing one would be a guess dressed as
        /// a check. The marker below therefore cannot match, and the run is expected to come back
        /// on the N500: prompt - the transcript is the deliverable, not the marker index.
        /// <para>
        /// It is worth running FIRST for what it is, not for what it prints. It is the only
        /// program here that stops on MON 347B under nd500x, and 347B is precisely the call our
        /// target architecture does NOT owe: real SINTRAN answers it. So this program failing on
        /// the C lane and WORKING here would be direct evidence for the forwarding model.
        /// </para>
        /// It is also the only multi-segment DOM - DATA in segment 1, PROG in segment 2, entry
        /// 0x1000A2DC - so it is the only test that can catch a loader assuming PROG is segment 1.
        /// </remarks>
        [Test]
        public void Nd500_BmFilere_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran(
                // MARKER, MEASURED 2026-09-01 and no longer a placeholder. The remarks above said there
                // was no measured banner and that inventing one would be a guess dressed as a check.
                // There is one now, taken from the program's own painted screen:
                //   ND-211226 B02   BACKUP MANAGER - FILE RESTORE   Version 890421
                //   BmFi:  Restore-file  File-statistics  User-statistics  BM  Exit
                // which matches the form names carved out of BM-FILERE-XX-B02:SEG. Taken from
                // the recorded output, not from a manual.
                "bm-filere-b02", "BACKUP MANAGER - FILE RESTORE", "BMFILERE",
                new[]
                {
                    // A TERMINAL TYPE, because this program is a FORMS program and asks SINTRAN
                    // for one. Read out of its own bytes on 2026-09-01 (parity masked):
                    //     +0x0B3840  "DDBTABLES-      :VTM"    <- template, six spaces, NO letter
                    //     +0x0B3CEA  "VTM ver. G03"
                    //     +0x0B3ABD  "Terminal type  is unknown."
                    // That is LINKER-B01's shape exactly - a G-generation VTM with the generation
                    // NOT baked into the template - and it is a different family from the LED
                    // programs, whose template carries a hard "E". The pack this fixture runs
                    // against is a G06 copy, so the table it wants IS present.
                    //
                    // 93 = Tandberg TDV 2200/9S ND-NOTIS, the same type the LED fixtures use, and
                    // present in the G06 menu LINKER-B01 printed (2 3 6 53 80 83 90 93 100 103 106
                    // 110 113 121 131 132 134 135). It is a SINTRAN command and MUST run before
                    // @nd-500 - inside the monitor there is no SINTRAN command line left.
                    //
                    // WHAT THIS IS AND IS NOT. It is not a fix for the NO SUCH PAGE seen on
                    // 2026-09-01 - that is SINTRAN's file-lookup error, carved out of SINTRAN's own
                    // error table, and nothing here claims a terminal type answers it. It removes
                    // ONE unmeasured difference between this fixture and every other forms program
                    // in the file, which ran without a type set and therefore never established
                    // what this program does with one.
                    "set-terminal-type,,93",

                    // A FILE FOR CONNECT NUMBER 100B. This is NOT copied from LED's recipe - the
                    // program asked for it, measured 2026-09-01 in the run with the terminal type:
                    //
                    //     MON 412B argc=4 ret=0x10028301 | [0] @0x080001B0=0x00000040 '@'
                    //
                    // 0x40 = 64 decimal = 100B octal, the connect number, and MON 412B is the
                    // file-as-segment call itself. So the domain wants a file there whatever its
                    // link-time attribute says.
                    //
                    // I ARGUED AGAINST THIS AND WAS WRONG, recorded because the wrong step is the
                    // reusable part: FileAsSegment is bit 25 of the segment ATT word and it is
                    // CLEAR on this domain, and I took that as evidence the step could not help.
                    // A link-time attribute and a runtime MON call are different things - the
                    // program can issue MON 412B itself with no attribute set anywhere. Reading
                    // the static header answered a question I had not asked.
                    //
                    // (SCRATCH) because SYSTEM's quota on the L packs is full, and 20 pages given
                    // explicitly because CREATE-FILE prompts for the count and a prompting SINTRAN
                    // command eats the next scripted line as its answer.
                    "create-file (scratch)bmwork:data,20",
                },
                monitorCommands: new[]
                {
                    // OPEN-FILE has to run INSIDE the monitor - at "@" it answers NO SUCH FILE
                    // NAME. The :DATA type is mandatory for the same reason.
                    "open-file (scratch)bmwork:data,100,wx",
                    "list-open-files",
                });

        /// <summary>
        /// LED-B03 under real SINTRAN - a PSEG/DSEG pair, not a :DOM.
        /// </summary>
        /// <remarks>
        /// The one domain on this pack that is BOTH a segment pair AND properly registered: the
        /// pack's DESCRIPTION-FILE:DESC names LED-B03, SCRATCH-DOMAIN and SCRATCH-SEG-01, and
        /// nothing else. So it is the control for the LINKAGE-LOAD-H02 result - if LED-B03 places
        /// from this pack and LINKAGE-LOAD-H02 does not, the difference is registration and not
        /// anything about segment pairs, which is the claim being tested.
        /// </remarks>
        [Test]
        public void Nd500_LedB03_UnderRealSintran_RealCpu_Capture()
            // EXPLICITLY CLEAR THE TERMINAL TYPE FIRST. Ronny, 2026-08-31: *"if you want to test
            // that terminal type is NOT set you need to make sure its not set by sending
            // SET-T-T,,0 first"*.
            //
            // The previous comment here claimed this domain "already reached its LED: prompt
            // without SET-TERMINAL-TYPE (measured 2026-08-27)" and drew a conclusion from it: that
            // LED-B03 differs from LED-NEW and LED-FORTRAN-A01, which both need the type set.
            // THAT CLAIM HAD NO CONTROL. Not SETTING the type is not the same as the type being
            // UNSET - if anything earlier in the boot or in the process left one in place, the
            // program inherits it and the fixture reads that as "this one does not need it".
            //
            // Sending SET-T-T,,0 makes the negative real: the type is known to be cleared at the
            // moment the domain starts, so reaching "LED:" now MEANS the program does not need
            // one, and failing to reach it means the 2026-08-27 conclusion was an artifact of
            // inherited state. Either outcome is worth more than the untested version.
            //
            // THE OTHER THREE STEPS ARE NOT OPTIONAL, and leaving them out is what made this
            // fixture measure nothing at all. MEASURED 2026-09-01: with only SET-T-T,,0 the run
            // reached "NO WELL DEFINED PROGRAM IN MEMORY" - PLACE-DOMAIN had never completed,
            // because the LED segments are stamped (211160B03-XX-01D:FLOPPY-USER) and that
            // directory was never entered. The terminal-type=0 experiment therefore never ran,
            // and before the runner assertion existed the fixture reported PASS anyway.
            //
            // The CREATE-FILE/OPEN-FILE pair is here for the same reason it is in every other
            // LED fixture: LED is linked with the loader F attribute, so a file must be
            // connected to 100B before RUN or it dies on NO SUCH PAGE after drawing its screen.
            // Without these, a failure could not be attributed to the terminal type - which is
            // the only thing this fixture is supposed to be varying.
            //
            // ── THE EXPERIMENT RAN, AND IT REFUTED THE 2026-08-27 CLAIM (measured 2026-09-01) ──
            // With the type genuinely cleared, LED-B03 does NOT reach "LED:". It starts, and
            // instead of painting a screen it asks the operator:
            //
            //     Available terminal types are:
            //          2: Teletype ASR 33  ...  93: Tandberg TDV 2200/9S ND-NOTIS  ...
            //     What is your terminal type?
            //
            // and a bare CR gets "This terminal type is unknown / Terminal type?" for as long as
            // the step will run. So LED-B03 needs a terminal type exactly like LED-FORTRAN-A01
            // and LED-NEW do - the family is uniform, and the earlier "this one is different"
            // reading was inherited state, which is the outcome this fixture was built to catch.
            //
            // THE MARKER IS THEREFORE THE QUESTION, NOT THE PROMPT. Waiting for "LED:" here would
            // be waiting for something the program has been measured never to print in this
            // configuration - the test would only ever time out, take 13 minutes doing it, and
            // say nothing. Waiting for the question makes the negative result the PASS condition,
            // and the assertion below is what stops it passing for the wrong reason.
        {
            RunDomainUnderRealSintran("led-b03", "What is your terminal type?", "LEDB03",
                   new[]
                   {
                       "enter-dir 211160B03,f-d-1,1",
                       "set-t-t,,0",
                       "create-file (scratch)ledwork:data,20",
                   },
                   monitorCommands: new[]
                   {
                       "open-file (scratch)ledwork:data,100,wx",
                   });

            // Parity first: the ND-100 console carries EVEN parity, so bit 7 is set on most
            // bytes and a plain Contains() finds nothing and passes silently.
            char[] flat = ConsoleText().ToCharArray();
            for (int i = 0; i < flat.Length; i++) flat[i] = (char)(flat[i] & 0x7F);
            string seen = new string(flat);

            // THE NEGATIVE IS THE POINT. Reaching the question is not enough - if a future
            // change let LED paint its screen anyway with no type set, this fixture would still
            // find its marker and go green while quietly measuring the opposite of what it says.
            Assert.That(seen, Does.Not.Contain("LED:"),
                "with SET-T-T,,0 the editor reached its LED: prompt anyway. That is the 2026-08-27 " +
                "claim coming back, and it would mean either the type was NOT actually cleared or " +
                "LED no longer needs one. Check the SET-T-T,,0 step landed at the @ prompt before " +
                "@ND-500, then re-read the console tail:\r\n" + Tail(seen, 600));

            // And it must have REJECTED the bare CR the runner prods it with - proof the program
            // is reading and judging our answer, not merely printing a menu once and stopping.
            Assert.That(seen, Does.Contain("This terminal type is unknown"),
                "LED printed the type menu but never rejected the empty answer, so it is not clear " +
                "it is in its terminal-type read loop at all. Console tail:\r\n" + Tail(seen, 600));
        }

        // ═════════════════════════════════════════════════════════════════════
        // DOES LED ACTUALLY WORK? - the terminal-type matrix (Ronny, 2026-08-31)
        //
        // Ronny: *"add in test to verify that LED works. Set-t-t,,93 (for TDV2200) or
        // set-t-t,,6 for vt100. we need to make sure its working"*.
        //
        // WHY THE TERMINAL TYPE DECIDES WHETHER LED WORKS AT ALL. An ND-500 program gets
        // its terminal type from SINTRAN (MON 16B MGTTY) and its terminal DEFINITION from a
        // DDBTABLES :VTM file. THE TYPE MUST EXIST IN THE TABLE THE PROGRAM LOADS. If it
        // does not, the program gets a terminal with no definition - no break tables - and
        // MON 503B DVINST can never terminate a line read. It looks exactly like a hung
        // program, and it is not one.
        //
        // ORDER MATTERS AS MUCH AS THE NUMBER. SET-TERMINAL-TYPE is a SINTRAN command and
        // must run BEFORE @ND-500. Answering LED own "Terminal type" prompt does NOT work -
        // that prompt is the FALLBACK reached only after MGTTY has already answered nothing.
        // These fixtures pass it as prePlaceCommands, which the runner issues at "@".
        //
        // WHAT IS ALREADY MEASURED, and what these fixtures re-check on THIS pack. Measured
        // 2026-08-27 on BIGDISK0-L-DOMS.IMG running LED-FORTRAN-A01, one boot per case:
        //
        //     nothing        printed the whole type table, stopped at "Terminal type "
        //     SET-T-T,,93    ACCEPTED - full-screen init (ESC Q, ESC[30;7;80l, four key
        //                    labels ESC P L10..L40 ESC \, ESC[1;1H)
        //     SET-T-T,,6     "THIS TERMINAL TYPE IS UNKNOWN / TERMINAL TYPE?"
        //
        // So on that pack VT100 = 6 DOES NOT EXIST - the list LED prints has no 6 and no
        // VT100 of any number. That is a fact about a TABLE, not about VT100, and this pack
        // is a different image, so it is re-measured here rather than assumed. Neither of
        // these fixtures asserts which way type 6 goes; the transcript reports it.
        //
        // THE THREE CASES ARE ONE EXPERIMENT. 0 is the control (type known-cleared), 93 is
        // the type expected to work, 6 is the type expected to be missing. Running only the
        // 93 case would not distinguish "93 works" from "any value works".
        // ═════════════════════════════════════════════════════════════════════

        /// <summary>
        /// LED-B03 with SET-TERMINAL-TYPE 93 (Tandberg TDV 2200) - the type Ronny uses and
        /// the one measured to be ACCEPTED against the shipped DDBTABLES-E09 table.
        /// </summary>
        /// <remarks>
        /// THIS IS THE ONE THAT IS SUPPOSED TO WORK. If LED reaches its prompt here and not
        /// in the type-0 control, the terminal type is doing exactly what it is documented to
        /// do. If it reaches the prompt in BOTH, then LED-B03 does not need a type at all and
        /// the 2026-08-27 result belongs to LED-FORTRAN-A01 only - which is worth knowing,
        /// because those two have been treated as one program more than once.
        /// </remarks>
        /// <summary>
        /// CROSS-LANE PROBE for the ND-5000 lane (asked 2026-09-09 14:20). Their LED-NEW, with the
        /// terminal type UNSET, walks segment-0 low addresses 0x4, 0x8, 0xC... with read protection
        /// violations at the exit path (P=0x0803F0F9, the MON 503B/output call). Question: does the
        /// FUNCTIONAL lane do the same with the type unset, or exit cleanly? On this lane an unset
        /// type makes LED ask "What is your terminal type?" and never reach LED: on a bare CR
        /// (Nd500_LedB03_UnderRealSintran_RealCpu_Capture, measured 2026-09-01), so this probe
        /// leaves SINTRAN's type UNSET (set-t-t,,0) and answers LED's own question with 93, then
        /// lets the runner type exit at LED:. The MON trail + TRAP lines in the test output are
        /// the answer; the console capture is D:\sintran-boot-capture-ledb03-notype93-realsintran.txt.
        /// </summary>
        [Test, Explicit("Cross-lane probe; needs the LED floppy on FD1 and the DOMS pack")]
        public void Nd500_LedB03_NoTerminalTypeAnswer93_UnderRealSintran_RealCpu_Probe()
        {
            RunDomainUnderRealSintran("led-b03", "LED:", "LEDB03-NOTYPE93",
                   new[]
                   {
                       "enter-dir 211160B03,f-d-1,1",
                       "list-directories-entered,,terminal",
                       "set-t-t,,0",
                       "create-file (scratch)ledwork:data,20",
                   },
                   // RUN 3 (2026-09-09 14:30): LED parks on a MON 1B read BEFORE it prints the type
                   // table, so prod #1's "93" was consumed there (console: "N500: run" then "93"),
                   // and the real question got bare CRs -> "This terminal type is unknown" x3.
                   // Answer 93 on every prod so the one that lands on the question is right.
                   inputs: new[] { "93", "93", "93" },
                   monitorCommands: new[]
                   {
                       "open-file (scratch)ledwork:data,100,wx",
                       "list-open-files",
                   });
        }

        [Test]
        public void Nd500_LedB03_TerminalType93_Tdv2200_UnderRealSintran_RealCpu_Capture()
        {
            RunDomainUnderRealSintran("led-b03", "LED:", "LEDB03-TT93",
                   new[]
                   {
                       // ENTER THE LED FLOPPY FIRST. The pack DESCRIPTION-FILE stamps this
                       // domain segments with (211160B03-XX-01D:FLOPPY-USER), so without the
                       // directory entered PLACE-DOMAIN answers "DIRECTORY NOT ENTERED" and
                       // RUN then says "NO WELL DEFINED PROGRAM IN MEMORY" - measured
                       // 2026-08-31, and it made both of these fixtures pass without ever
                       // starting LED. Unit 1, same step the LINKAGE-LOADER fixture uses.
                       "enter-dir 211160B03,f-d-1,1",
                       // Prints what the unit ACTUALLY mounted as - ENTER-DIRECTORY has been
                       // measured to ignore the name it is given and use the volume label.
                       "list-directories-entered,,terminal",
                       // THE SETTING UNDER TEST. It is a SINTRAN command and must be issued
                       // BEFORE @ND-500; answering LED own "Terminal type" prompt does not
                       // work, because that prompt is the fallback reached only after MGTTY
                       // has already answered nothing.
                       "set-t-t,,93",
                       // ── A FILE FOR THE "FILE AS SEGMENT" ATTRIBUTE ───────────────
                       // ND-60.136.04A 6.2.1: a data segment linked with the loader's "F"
                       // attribute "will at execution time be assigned to a file through
                       // the FSCNT call (MON 412B)". The program does NOT open that file;
                       // the operator does, before RUN. Create it here, connect it below.
                       //
                       // WHY (SCRATCH) AND NOT (SYSTEM): on the L packs SYSTEM quota is
                       // exactly full - 16413 reserved, 16413 used - so CREATE-FILE under
                       // SYSTEM answers NO MORE PAGES AVAILABLE FOR THIS USER while the
                       // volume still has thousands of pages free.
                       //
                       // NOT VERIFIED ON THIS PACK: that a (SCRATCH) user exists here at
                       // all. If it does not, CREATE-FILE says so in the transcript and
                       // the OPEN-FILE below fails visibly too - which is the point of
                       // issuing both rather than silently skipping.
                       //
                       // 20 PAGES, GIVEN EXPLICITLY. CREATE-FILE prompts for the page
                       // count when it is left out, and a prompting SINTRAN command eats
                       // the NEXT scripted line as its answer.
                       "create-file (scratch)ledwork:data,20",
                   },
                   monitorCommands: new[]
                   {
                       // CONNECT IT TO 100B = 64 decimal, the bottom of the connect range
                       // and the first number FSCNT asks for. The file TYPE is mandatory:
                       // "(SCRATCH)LEDWORK,100,WX" answers NO SUCH FILE NAME even though
                       // OPEN-FILE is documented as defaulting the type to :DATA.
                       "open-file (scratch)ledwork:data,100,wx",
                       // Prints what is actually connected, so a rejected OPEN-FILE cannot
                       // be mistaken for a successful one further down the transcript.
                       "list-open-files",
                   });

            // ── WHAT LED ACTUALLY DID ────────────────────────────────────────────
            // The console carries ND-100 EVEN PARITY, so bit 7 is set on most bytes and a
            // plain Contains("ESC[") finds nothing. Mask the parity off before looking, or
            // the check silently never matches and the test passes for the wrong reason.
            string raw = ConsoleText();
            char[] flat = raw.ToCharArray();
            for (int i = 0; i < flat.Length; i++) flat[i] = (char)(flat[i] & 0x7F);
            string seen = new string(flat);

            // 1. THE TYPE WAS ACCEPTED. Before DDBTABLES-E09 was replaced with the E11
            // table (2026-08-31) type 6 answered exactly this, because E09 held no VT100
            // of any number - measured, zero occurrences of "VT100" in the whole file.
            Assert.That(seen, Does.Not.Contain("TERMINAL TYPE IS UNKNOWN"),
                "SET-TERMINAL-TYPE 93 was REJECTED - the type is not in the DDBTABLES table this " +
                "pack loads. Check (SYSTEM)DDBTABLES-E09:VTM: the programs build the name from " +
                "the template 'DDBTABLES-E     :VTM', so only an E-generation table is ever found.");

            // 2. LED ACTUALLY STARTED. "NO WELL DEFINED PROGRAM IN MEMORY" means PLACE-DOMAIN
            // never completed, and the shared runner treats that as a normal return - so
            // without this the fixture measures nothing at all.
            Assert.That(seen, Does.Not.Contain("NO WELL DEFINED PROGRAM IN MEMORY"),
                "the domain was never placed, so nothing about the terminal type was tested. " +
                "Usually the LED floppy is not mounted or 211160B03 was not entered on unit 1.");

            // 3. LED DROVE THE SCREEN, with the sequences THIS terminal type produces.
            // The TDV signature is ESC Q, then ESC[30;7;80l / ESC[62;62h, then four programmable key labels ESC P L10..L40 ESC \\ - matching the 2026-08-27 recording exactly.
            // Checking a type-SPECIFIC signature rather than just "some escape byte" is what
            // makes the two fixtures distinguishable: if the type were being ignored, both
            // would emit the same thing and one of them would fail here.
            bool sawTdvInit = seen.Contains("\u001bQ") || seen.Contains("[30;7;80l") || seen.Contains("PL10");
            Assert.That(sawTdvInit, Is.True,
                "LED started but did not send the screen-init sequence expected for terminal " +
                "type 93. Console tail follows:\r\n" + Tail(seen, 600));
        }

        /// <summary>
        /// T1.5 - LED-B03 EDIT-AND-SAVE on the functional lane. LED reaching LED: and exiting
        /// clean is already witnessed (TT93 above). This drives the REAL job: cross into the work
        /// area, type a line of text, return home, WRITE the region to a file, and exit.
        ///
        /// THE INPUT MODEL, read from ND-60.266.2 (LED User Guide), demonstration pages 36-40:
        ///   - The "LED:" prompt is the HOME COMMAND line. Word commands are typed here directly -
        ///     that is exactly why the runner's plain "exit" reaches "&lt;Exit LED Editor&gt;".
        ///   - To type TEXT you press the HOME key (the slanted arrow on NOTIS keyboards); the
        ///     cursor drops into the work area "below the M of Main". You type, then press HOME
        ///     AGAIN to return to the command line.
        ///   - To save (page 40): "press the home key, type write, press RETURN three times, and
        ///     press the home key again". The three RETURNs accept WRITE-FILE's default file name
        ///     and its confirmations; the extra CRs are harmless if it does not prompt.
        ///   - HOME key for TDV 2200 (type 93) = GS 0x1D (RetroTerm TDV-KEYBOARD-COMPLETE-REFERENCE
        ///     row B48, citing the TDV-2200/9 User's Guide ND-30.003.04). It is a bare control byte
        ///     with NO trailing CR, which is why this uses sessionAction + raw SerialDataOutput
        ///     rather than sessionInputs (which always appends a CR).
        ///
        /// FIRST-RUN INTENT: this is a MEASUREMENT as much as an assertion. The console capture in
        /// the test output is the record - it shows whether the typed text lands in the buffer and
        /// whether WRITE engages. The assertion is deliberately conservative (LED echoed our text);
        /// a green here means "read the capture and confirm the save" - it does not by itself prove
        /// the pack file changed, which is the next step once the input model is confirmed.
        /// </summary>
        [Test, Explicit("T1.5 edit-and-save; needs the LED floppy on FD1 and the DOMS pack; ~6-min boot")]
        public void Nd500_LedB03_EditAndSave_UnderRealSintran_RealCpu_Probe()
        {
            const string ledText = "T1.5 LED EDIT AND SAVE WITNESS";
            RunDomainUnderRealSintran("led-b03", "LED:", "LEDB03-EDITSAVE",
                   new[]
                   {
                       "enter-dir 211160B03,f-d-1,1",
                       "list-directories-entered,,terminal",
                       "set-t-t,,93",
                       "create-file (scratch)ledwork:data,20",
                       // OUTPUT FILE FOR THE SAVE. MEASURED run 4 (2026-09-09): LED's WRITE-FILE
                       // does NOT create a file - `write (scratch)t15out:symb` answered "No such
                       // file name", and a bare name answered "No default file name" (run 1). Under
                       // `@LED "name"` LED creates the file at start; under PLACE-DOMAIN it does not.
                       // So the file must already exist: create it here, then WRITE-FILE into it.
                       // :SYMB is LED's symbolic-text file type.
                       "create-file (scratch)t15out:symb,20",
                   },
                   monitorCommands: new[]
                   {
                       "open-file (scratch)ledwork:data,100,wx",
                       "list-open-files",
                   },
                   sessionAction: () =>
                   {
                       // Small helpers over the raw harness floor. Each input is sent only once the
                       // CPU is WAIT-parked on a MON 1B read (LED waiting for the next byte).
                       void Home()
                       {
                           if (!RunUntilParkedOnInput(120_000))
                               Flush("[EDITSAVE] not parked on a read before HOME - sending GS anyway");
                           Flush("[EDITSAVE] HOME key (GS 0x1D)");
                           _machine.SerialDataOutput((char)0x1D); // TDV HOME, bare, no CR
                       }
                       void Line(string s)
                       {
                           if (!RunUntilParkedOnInput(120_000))
                               Flush($"[EDITSAVE] not parked before '{s}' - sending anyway");
                           Flush($"[EDITSAVE] line '{s}'");
                           Type(s); // appends CR
                       }

                       // 1) Cross into the work area, type one line, return to the command line.
                       Home();
                       Line(ledText);
                       Home();
                       // 2) Save. MEASURED runs 1+4 (2026-09-09): the GS HOME crossing and the
                       // work-area text both work; the SAVE is what needed pinning. WRITE-FILE does
                       // NOT create a file - a bare CR gave "No default file name" (run 1) and a
                       // non-existent name gave "No such file name" (run 4). The target is now
                       // pre-created in prePlaceCommands ((scratch)t15out:symb), so WRITE-FILE writes
                       // into an existing file. One trailing CR accepts any overwrite confirmation.
                       // Read the transcript for LED's "N lines written"/success line.
                       Line("write");
                       Line("(scratch)t15out:symb");
                       Line("");
                       // 3) Leave the editor.
                       Line("exit");
                       RunUntilAnyInstrumented(ConsoleLength(), 120_000, "Exit LED Editor", "N500:");
                   });

            string raw = ConsoleText();
            char[] flat = raw.ToCharArray();
            for (int i = 0; i < flat.Length; i++) flat[i] = (char)(flat[i] & 0x7F); // ND-100 even parity
            string seen = new string(flat);

            // CONSERVATIVE. The measurement is the transcript; this fails only if LED never took
            // our text into the buffer at all - which would mean the HOME-key crossing (GS 0x1D)
            // or the work-area input model is not what the guide describes.
            Assert.That(seen, Does.Contain("LED EDIT AND SAVE"),
                "LED did not echo our typed text into the work area, so the HOME-key crossing " +
                "(GS 0x1D) or the work-area input model is not what we assumed. Console tail:\r\n" +
                Tail(seen, 800));

            // THE SAVE ACTUALLY HAPPENED. MEASURED run 5 (2026-09-09): with the target pre-created,
            // WRITE-FILE (scratch)t15out:symb answered "1 lines written" - LED took the work-area
            // line and wrote it to a SINTRAN file on the functional lane. That "N lines written"
            // reply is LED's own confirmation the write reached the filesystem; it distinguishes a
            // real save from the "No such file name"/"No default file name" refusals of runs 1+4.
            // (An out-of-band read-back off the pack is precluded here: the harness discards pack
            // writes - the DOMS image mtime is unchanged across runs - so LED's reply is the witness.)
            Assert.That(seen, Does.Contain("lines written"),
                "LED echoed our text but WRITE-FILE did not report a save. Runs 1+4 hit 'No default " +
                "file name' / 'No such file name' - WRITE-FILE does not create files, so the target " +
                "(scratch)t15out:symb must be pre-created in prePlaceCommands. Console tail:\r\n" +
                Tail(seen, 800));
        }

        /// <summary>
        /// LED-B03 with SET-TERMINAL-TYPE 6 (VT100) - measured on a SIBLING pack to be a type
        /// that does not exist there. Re-measured here because the table, not the terminal,
        /// decides.
        /// </summary>
        /// <remarks>
        /// I HAVE NOT VERIFIED that type 6 is absent on THIS pack - the 2026-08-27
        /// measurement was on BIGDISK0-L-DOMS.IMG with LED-FORTRAN-A01. This fixture
        /// exists to answer that, so the expected outcome is deliberately not asserted:
        /// "THIS TERMINAL TYPE IS UNKNOWN" and a working full-screen init are BOTH useful
        /// answers, and only the transcript can say which one this pack gives.
        /// </remarks>
        [Test]
        public void Nd500_LedB03_TerminalType6_Vt100_UnderRealSintran_RealCpu_Capture()
        {
            RunDomainUnderRealSintran("led-b03", "LED:", "LEDB03-TT6",
                   new[]
                   {
                       // ENTER THE LED FLOPPY FIRST. The pack DESCRIPTION-FILE stamps this
                       // domain segments with (211160B03-XX-01D:FLOPPY-USER), so without the
                       // directory entered PLACE-DOMAIN answers "DIRECTORY NOT ENTERED" and
                       // RUN then says "NO WELL DEFINED PROGRAM IN MEMORY" - measured
                       // 2026-08-31, and it made both of these fixtures pass without ever
                       // starting LED. Unit 1, same step the LINKAGE-LOADER fixture uses.
                       "enter-dir 211160B03,f-d-1,1",
                       // Prints what the unit ACTUALLY mounted as - ENTER-DIRECTORY has been
                       // measured to ignore the name it is given and use the volume label.
                       "list-directories-entered,,terminal",
                       // THE SETTING UNDER TEST. It is a SINTRAN command and must be issued
                       // BEFORE @ND-500; answering LED own "Terminal type" prompt does not
                       // work, because that prompt is the fallback reached only after MGTTY
                       // has already answered nothing.
                       "set-t-t,,6",
                       // ── A FILE FOR THE "FILE AS SEGMENT" ATTRIBUTE ───────────────
                       // ND-60.136.04A 6.2.1: a data segment linked with the loader's "F"
                       // attribute "will at execution time be assigned to a file through
                       // the FSCNT call (MON 412B)". The program does NOT open that file;
                       // the operator does, before RUN. Create it here, connect it below.
                       //
                       // WHY (SCRATCH) AND NOT (SYSTEM): on the L packs SYSTEM quota is
                       // exactly full - 16413 reserved, 16413 used - so CREATE-FILE under
                       // SYSTEM answers NO MORE PAGES AVAILABLE FOR THIS USER while the
                       // volume still has thousands of pages free.
                       //
                       // NOT VERIFIED ON THIS PACK: that a (SCRATCH) user exists here at
                       // all. If it does not, CREATE-FILE says so in the transcript and
                       // the OPEN-FILE below fails visibly too - which is the point of
                       // issuing both rather than silently skipping.
                       //
                       // 20 PAGES, GIVEN EXPLICITLY. CREATE-FILE prompts for the page
                       // count when it is left out, and a prompting SINTRAN command eats
                       // the NEXT scripted line as its answer.
                       "create-file (scratch)ledwork:data,20",
                   },
                   monitorCommands: new[]
                   {
                       // CONNECT IT TO 100B = 64 decimal, the bottom of the connect range
                       // and the first number FSCNT asks for. The file TYPE is mandatory:
                       // "(SCRATCH)LEDWORK,100,WX" answers NO SUCH FILE NAME even though
                       // OPEN-FILE is documented as defaulting the type to :DATA.
                       "open-file (scratch)ledwork:data,100,wx",
                       // Prints what is actually connected, so a rejected OPEN-FILE cannot
                       // be mistaken for a successful one further down the transcript.
                       "list-open-files",
                   });

            // ── WHAT LED ACTUALLY DID ────────────────────────────────────────────
            // The console carries ND-100 EVEN PARITY, so bit 7 is set on most bytes and a
            // plain Contains("ESC[") finds nothing. Mask the parity off before looking, or
            // the check silently never matches and the test passes for the wrong reason.
            string raw = ConsoleText();
            char[] flat = raw.ToCharArray();
            for (int i = 0; i < flat.Length; i++) flat[i] = (char)(flat[i] & 0x7F);
            string seen = new string(flat);

            // 1. THE TYPE WAS ACCEPTED. Before DDBTABLES-E09 was replaced with the E11
            // table (2026-08-31) type 6 answered exactly this, because E09 held no VT100
            // of any number - measured, zero occurrences of "VT100" in the whole file.
            Assert.That(seen, Does.Not.Contain("TERMINAL TYPE IS UNKNOWN"),
                "SET-TERMINAL-TYPE 6 was REJECTED - the type is not in the DDBTABLES table this " +
                "pack loads. Check (SYSTEM)DDBTABLES-E09:VTM: the programs build the name from " +
                "the template 'DDBTABLES-E     :VTM', so only an E-generation table is ever found.");

            // 2. LED ACTUALLY STARTED. "NO WELL DEFINED PROGRAM IN MEMORY" means PLACE-DOMAIN
            // never completed, and the shared runner treats that as a normal return - so
            // without this the fixture measures nothing at all.
            Assert.That(seen, Does.Not.Contain("NO WELL DEFINED PROGRAM IN MEMORY"),
                "the domain was never placed, so nothing about the terminal type was tested. " +
                "Usually the LED floppy is not mounted or 211160B03 was not entered on unit 1.");

            // 3. LED DROVE THE SCREEN, with the sequences THIS terminal type produces.
            // The VT100 signature is ESC[?3l - DECCOLM reset, i.e. "go to 80 columns", which is precisely what type 6 means - followed by ESC[2J ESC[1;1H (clear and home). Note it is NOT the TDV sequence: same program, same pack, different terminal type.
            // Checking a type-SPECIFIC signature rather than just "some escape byte" is what
            // makes the two fixtures distinguishable: if the type were being ignored, both
            // would emit the same thing and one of them would fail here.
            bool sawVt100Init = seen.Contains("[?3l") || seen.Contains("[2J");
            Assert.That(sawVt100Init, Is.True,
                "LED started but did not send the screen-init sequence expected for terminal " +
                "type 6. Console tail follows:\r\n" + Tail(seen, 600));
        }


        /// <summary>
        /// LINKAGE-LOAD-H02 (the ND LINKAGE-LOADER) under real SINTRAN, placed from the
        /// distribution floppy.
        /// </summary>
        /// <remarks>
        /// <para><b>Why the floppy and not the pack</b></para>
        /// BIGDISK0-L-DOMS.IMG carries LINKAGE-LOAD-H02:PSEG and :DSEG and STILL answers
        /// NO SUCH DOMAIN. Its DESCRIPTION-FILE:DESC registers LED-B03, SCRATCH-DOMAIN and
        /// SCRATCH-SEG-01 and nothing else - read out of the pack, not inferred. The floppy's
        /// own description file is the only one on this box that registers the loader, so it is
        /// mounted on fd0 (see Setup) and entered here.
        /// <para><b>Two wrong guesses already spent on this</b></para>
        ///  - that the description file was missing. It is present on both media.
        ///  - that the absent :LINK file was the blocker. It was added to a copy of the pack and
        ///    PLACE-DOMAIN still answered NO SUCH DOMAIN.
        /// The install spec's four-file list was a good lead and still the wrong answer; reading
        /// the table itself took one command.
        /// <para><b>The ENTER-DIRECTORY dialogue</b></para>
        /// Three sub-prompts, each answered by the next array entry, carved from
        /// Installation\INSTALL-ND-LINKAGE-LOADER-AND-BACKUP-SYSTEM.md:64-70:
        ///     DIRECTORY NAME: (empty CR - taken from the floppy's own volume label)
        ///     DEVICE NAME:    FLOPPY-DISC-1
        ///     UNIT:           0
        /// <para>
        /// This is NOT a domain that prints a banner and returns - LINKAGE-LOAD-H02 is a
        /// PSEG/DSEG pair, not a :DOM, so a stop in the loader is a real and expected finding
        /// rather than a defect in this test. The marker is the loader's own prompt.
        /// </para>
        /// </remarks>
        [Test]
        public void Nd500_LinkageLoader_UnderRealSintran_RealCpu_Capture()
            => RunDomainUnderRealSintran(
                // NAME THE DIRECTORY, not just the user. MEASURED 2026-08-27: with
                // "(FLOPPY-USER)LINKAGE-LOAD-H02" both PLACE-DOMAIN attempts answered
                //     NO SPACE IN DEFAULT DIRECTORIES
                // which does NOT mean the disc is full - it means "not in your DEFAULT
                // directories". "(FLOPPY-USER)X" names a USER and no DIRECTORY, so SINTRAN
                // searches only the defaults, and the floppy is not one of them even though
                // ENTER-DIRECTORY succeeded. The same run proves it was entered:
                //     DIR INDEX  0 : DISC-75MB-1   UNIT 0 : PACK-ONE
                //     DIR INDEX 40 : FLOPPY-DISC-1 UNIT 0 : 210319H02-XX-01D
                // So "entered" and "searched by default" are DIFFERENT things, and a listing
                // that shows the mount is not evidence the name will resolve.
                //
                // The short form is used because that is how the domain's own
                // DESCRIPTION-FILE:DESC names its segments - read out of the floppy, 5 printable
                // runs in 22528 bytes, including "(210319H02:FLOPPY-USER)LINKAGE-LOAD-H02". The
                // directory mounts under the full LABEL (ENTER-DIRECTORY ignores the name it is
                // given), so this relies on SINTRAN's prefix matching, "210319H02" being a prefix
                // of "210319H02-XX-01D". If that is not how COMPS works the transcript will say
                // NO SUCH FILE NAME instead, which is a different and equally informative answer.
                // THE MARKER IS THE BANNER, CARVED FROM THE 1988 DSEG - not the initials "NLL".
                // Read out of ND/500/linkage-loader/linkage-load-h02.dseg, the shipped
                // artefact dated 3 March 1988, the program's own text is
                //     ND-Linkage-Loader -  H.02
                // with the prompt "Nll entered:" and an error set that includes
                // "*** N-500 LINKAGE-LOADER is aborted ***".
                // "NLL" appeared in that file only as a command word, never as anything the
                // program prints on startup, so the old marker could not have matched even a
                // perfectly healthy run. Same mistake as waiting for "LED:" from a program that
                // paints a screen: the marker was a guess about what a program prints, when the
                // program itself was sitting on disk available to be read.
                "(210319H02:FLOPPY-USER)LINKAGE-LOAD-H02", "ND-Linkage-Loader", "LINKAGELOADER",
                // ENTER IT AS "210319H02", THE SHORT NAME - NOT by leaving the name blank.
                //
                // Blank takes the directory name FROM THE VOLUME LABEL, so it mounts as
                // "210319H02-XX-01D". But the domain's own DESCRIPTION-FILE:DESC on that floppy
                // names its segments with the SHORT form - read out of the file, 5 printable runs
                // in 22528 bytes:
                //     '@@LINKAGE-LOAD-H02'
                //     '(210319H02:FLOPPY-USER)LINKAGE-LOAD-H02'
                //     '(210319H02:FLOPPY-USER)SCRATCH-SEG-01'
                // So with the label form the domain resolves but its :PSEG/:DSEG opens are looked
                // up in a directory that does not exist, and the failure surfaces LATER as a file
                // error rather than at ENTER-DIRECTORY. The sibling octobus harness already
                // carries this warning and measured it: MON 50 opened the full-label name for the
                // domain and the SHORT name for the segments, in the same run.
                //
                // LIST-DIRECTORIES-ENTERED prints what it is ACTUALLY mounted as, so the
                // transcript records the name rather than leaving it to be assumed - and a
                // 2026-07-31 note says ENTER-DIRECTORY has been seen to IGNORE the supplied name
                // and use the label anyway. If that happens the prefix matcher may still resolve
                // it, since "210319H02" is a prefix of "210319H02-XX-01D"; the listing is what
                // tells us which case we are in.
                new[]
                {
                    "enter-dir 210319H02,f-d-1,0",
                    // UNIT 1 = the LED distribution floppy on FD1. ND's own LED install procedure
                    // (PD sheet ND-211160-2-EN section 2) opens with exactly this step, because the
                    // domain's segments are named relative to that directory. Here it is needed for
                    // a different reason: the pack's DESCRIPTION-FILE points the LINKAGE-LOADER's
                    // scratch segment at (211160B03-XX-01D:FLOPPY-USER), and without the directory
                    // entered that resolves to DIRECTORY NOT ENTERED and EXIT then fails with
                    // "Illegal physical segment". [measured 2026-08-28]
                    "enter-dir 211160B03,f-d-1,1",
                    // Prints what each unit ACTUALLY mounted as. ENTER-DIRECTORY has been measured
                    // to ignore the name it is given and use the volume label, so this is the only
                    // record of which directories are really available to the loader.
                    "list-directories-entered,,terminal",

                    // A FILE FOR CONNECT NUMBER 101B - the program asked for it. MON census of the
                    // 2026-09-02 00:00 run at HEAD (the MON-call exchange this fixture prints):
                    //
                    //     MON 412B argc=4 ret=0xB0000989 | [0] @0xB000290C=0x00000041 'A' ...
                    //
                    // 0x41 = 65 = 101B, one above the 100B BM-FILERE and LED ask for. The call
                    // comes early (entry ~67 of 400), and the NO SUCH PAGE that C1a had turned
                    // into - after `Illegal physical segment` was fixed on 2026-08-29 and stopped
                    // masking it - comes at EXIT, when the loader writes to that segment. Same
                    // mechanism as D4, measured for THIS program rather than copied from it.
                    // (SCRATCH) because SYSTEM's quota is full on the L packs; 20 pages given
                    // explicitly because CREATE-FILE prompts for the count.
                    //
                    // AND IT DID NOT CHANGE THE ERROR - measured 2026-09-02 00:09, same run
                    // otherwise: LIST-OPEN-FILES shows `101B 101B wx (PACK-ONE:SCRATCH)NLLWORK:
                    // DATA;1`, the MON exchange is identical to the run without the file in all 68
                    // recorded calls, and EXIT still answers NO SUCH PAGE. So the loader's NO SUCH
                    // PAGE at EXIT is NOT the 101B file (or not only). The step stays because the
                    // program asks for the file; what EXIT does is the open question - the
                    // exchange log ends long before EXIT, so the instrument for it is a MON ring
                    // around EXIT, not this first-N log.
                    "create-file (scratch)nllwork:data,20",

                    // THE UNCAPPED TRAIL (ND500_MONLOG, run 2026-09-02 00:24) SHOWS FOUR 412B CALLS,
                    // not one: connect numbers 0x45, 0x44, 0x43 early in the run (#1304/#1318/#1332)
                    // and 0x41 later (#1464) - 105B, 104B, 103B and 101B. The first-N exchange log
                    // had shown only the last of them. After EXIT the user process makes no more
                    // MON calls; the run ends in 11 page faults at 0x10000000 (logical segment 2,
                    // psn 14) and SINTRAN's NO SUCH PAGE. So the loader wants files on all four
                    // connect numbers, and one file was never going to be enough.
                    //
                    // WITH ALL FOUR CONNECTED (run 00:33, LIST-OPEN-FILES shows 101B/103B/104B/105B):
                    // STILL NO SUCH PAGE, and the trail is the same - all four 412B answered K=0
                    // in both runs, so the files were accepted and are NOT what EXIT stumbles on.
                    // What EXIT stumbles on: after the last byte of "EXIT" is read (MON 1B), the
                    // process faults at 0x10000000 - the FIRST byte of logical segment 2, physical
                    // segment 14, a segment that appears in the trail for the first time right
                    // there. The swapper answers each fault with a 377B (FN 0x0A) and restarts the
                    // instruction; 11 faults later SINTRAN prints NO SUCH PAGE. So segment 2 has a
                    // valid capability and no page behind it - a swap-in request SINTRAN cannot
                    // satisfy, which is what "NO SUCH PAGE" says about a FILE. Which file backs the
                    // loader's segment 2 (the domain being built? END-DOMAIN's CLOSE-SEGMENT?) is
                    // the open question; it is a file-system question, not a CPU one.
                    "create-file (scratch)nllwork3:data,20",
                    "create-file (scratch)nllwork4:data,20",
                    "create-file (scratch)nllwork5:data,20",
                },
                // No pre-marker prods: with the swapper in place the loader reaches its banner on
                // its own, and a bare CR sent before it does is an ANSWER to a prompt that has not
                // happened yet.
                inputs: null,
                monitorCommands: new[]
                {
                    // Inside the monitor, before PLACE-DOMAIN (at "@" it answers NO SUCH FILE
                    // NAME); the :DATA type is mandatory for the same reason. 101B, not 100B -
                    // see the create-file note above.
                    "open-file (scratch)nllwork:data,101,wx",
                    // The other three the trail showed (see the create-file note): 103B/104B/105B.
                    "open-file (scratch)nllwork3:data,103,wx",
                    "open-file (scratch)nllwork4:data,104,wx",
                    "open-file (scratch)nllwork5:data,105,wx",
                    "list-open-files",
                },
                // THE SESSION. Straight out of ND-60.136.04A:2058, the manual's own smoke test:
                //     SET-DOMAIN "MY-DOMAIN" / LOAD-SEGMENT TESTPROG / EXIT
                // This is the point of the whole exercise - reaching the banner only proves the
                // program STARTS. Until it is asked to do something, nothing is known about
                // whether MON calls, segment loading or the file system work under it.
                //
                // EXIT is last and is not optional: it leaves the loader through its own quit
                // path, so the run ends the way the program intends rather than by us abandoning a
                // process parked on a read.
                //
                // LOAD A REAL LIBRARY, NOT A NAME THAT CANNOT RESOLVE.
                //
                // The first version of this session loaded "TESTPROG", which does not exist, and
                // got "NO SUCH FILE NAME". That proved the command was PARSED AND EXECUTED - a
                // real answer from a running loader - but it exercised none of LOAD-SEGMENT's
                // actual job, which is reading a relocatable segment and linking it.
                //
                // LOAD-SEGMENT takes an :NRF (ND-500 relocatable format), per the reference
                // manual's own syntax `LOAD-SEGMENT (libraries)planc-lib`. MEASURED 2026-08-28:
                // the four images this fixture can mount carry ZERO :NRF files between them, so
                // the old step could not have succeeded whatever name it was given.
                //
                // PLANC-LIB-B:NRF is real, 18466 bytes, and IS on this box - on the ND-10340
                // (SIBAS-II for ND-500) floppy set at
                //     ND/tingo/8_nd_f0b_nd-10340d-part5.img   (FLOPPY-USER)PLANC-LIB-B:NRF
                // Its first bytes decode to the ASCII run-time name "PLANC-500-RUN-821019", so
                // the extraction is confirmed by CONTENT and not just by size.
                //
                // PUT IT ON A PACK COPY, never on the original (ndfs Python 0.0.7; anything
                // before 0.0.5 writes the allocation bitmap byte-swapped and can hand out pages
                // SINTRAN already uses):
                //     fs.write_file('SYSTEM/PLANC-LIB-B:NRF', data, parity='none')
                // verify_integrity() was True before AND after, and the readback was byte-exact.
                // Point the run at it with RETROCORE_BIGDISK0L=BIGDISK0-L-NRF.IMG.
                //
                // If the pack in use does NOT carry it, this answers "NO SUCH FILE NAME" again -
                // still a valid, self-explaining outcome rather than a hang.
                // SCRATCH-DOMAIN WITHOUT QUOTES (2026-09-02), not a new "MY-DOMAIN". The manual
                // (ND-60.136.04A 6.1.1): quotes CREATE a new domain; without them the domain must
                // exist, and SCRATCH-DOMAIN is the default that the pack's description file
                // actually carries (SCRATCH-DOMAIN + SCRATCH-SEG-01). With "MY-DOMAIN", EXIT
                // faulted 11 times on the first byte of a segment created during the session
                // (physical segment 14) and SINTRAN answered NO SUCH PAGE - a segment with no
                // file page behind it. Whether a NEW domain's segment file is what has no pages
                // is exactly what this change measures; the segment-table dump after the
                // session (see the runner) names the segment either way.
                //
                // MEASURED 2026-09-02 01:04 (functional lane): PASSES. LOAD-SEGMENT loads, EXIT
                // writes to file 101B (MON 76B/120B with [0]=0x41), closes it (43B) and leaves
                // through MON 0B; zero NO SUCH PAGE; the table after the session has the loader's
                // own PSEG/DSEG at 13B/14B and nothing above. So the pageless segment of the
                // "MY-DOMAIN" runs was the new domain's own segment, which this pack cannot back
                // ([I]: SYSTEM's quota is full on the L packs - not measured). The C1a error
                // was a test-recipe error, not a CPU or SINTRAN defect.
                sessionInputs: new[] { "SET-DOMAIN SCRATCH-DOMAIN", "LOAD-SEGMENT PLANC-LIB-B", "EXIT" },
                // The prompt carved from the shipped 1988 DSEG at 0x004770 - 'Nll: ', mixed case.
                // H.02 changed it from the D-era "NLL:" that ND-60.136.04A still prints.
                sessionPrompt: "Nll:");

        /// <summary>
        /// Shared body: boot, log in, define the swap file, enter the ND-500 monitor, attach the
        /// real CPU, PLACE-DOMAIN + RUN, then assert the MON PATH rather than the console.
        /// </summary>
        /// <param name="domain">Domain name as typed at the N500: prompt.</param>
        /// <param name="expectMarker">A string the program prints when it really runs.</param>
        /// <param name="tag">Short label for the log lines and the capture filenames.</param>
        /// <param name="prePlaceCommands">
        /// Monitor commands typed after the swap file is defined and BEFORE PLACE-DOMAIN, or null.
        /// This exists for domains that are not reachable from the booted pack - LINKAGE-LOAD-H02
        /// needs ENTER-DIRECTORY on the distribution floppy first, because that floppy carries the
        /// only DESCRIPTION-FILE:DESC on this box that registers it. A parameter rather than a
        /// second copy of this method: the dialogue IS the evidence, so two divergent copies would
        /// make two runs incomparable.
        /// </param>
        /// <param name="inputs">
        /// What to type at the program's OWN prompts, one entry per prod, or null for a bare CR
        /// each time. This exists because a bare CR is an ANSWER, not a neutral nudge - and for
        /// two programs in this corpus it is the WRONG answer.
        /// <para>
        /// MEASURED 2026-08-27, and it corrects a claim I had already written down: LED-NEW and
        /// LED-FORTRAN-A01 were recorded as parking "wanting a FILE NAME". They are not. Both
        /// print the whole SINTRAN terminal-type table and stop at "Terminal type ", and the bare
        /// CR the prod sent answered that question with nothing:
        ///     Terminal type
        ///     THIS TERMINAL TYPE IS UNKNOWN
        ///     TERMINAL TYPE?
        /// three times, once per prod. The program was never stuck - it was being answered wrongly
        /// by the instrument, and the transcript said so in plain English the whole time.
        /// </para>
        /// <para>
        /// The proper fix is SET-TERMINAL-TYPE at the SINTRAN prompt (see the LED tests), because
        /// LED asks SINTRAN for the type via MON 16B MGTTY rather than asking the user. This list
        /// is the SECOND line of defence: if the program asks anyway, answer it with a real type
        /// number instead of an empty line. Keeping both means the transcript distinguishes "the
        /// MON 16B answer worked" from "we had to type it".
        /// </para>
        /// </param>
        /// <param name="monitorCommands">
        /// Commands typed at the ND-500 monitor prompt "N500:", after DEFINE-SWAP-FILE and
        /// BEFORE PLACE-DOMAIN, or null. This is NOT the same hook as prePlaceCommands: those
        /// go to the SINTRAN "@" prompt before @ND-500 reaches the monitor at all.
        /// <para>
        /// WHAT IT IS FOR. A domain can be linked with a data segment carrying the linkage
        /// loader's "F" attribute - ND-60.136.04A 6.2.1: "File as segment. The data segment
        /// will at execution time be assigned to a file through the FSCNT call (MON 412B)."
        /// Such a program never opens that file itself; it expects the file number to be open
        /// already, and THE OPERATOR opens it, at this prompt:
        ///     N500: OPEN-FILE (SCRATCH)LEDWORK:DATA,100,WX
        /// 100B = 64 decimal is the bottom of the connect range, and 64 is the number FSCNT
        /// asks for first. Without it the program dies on NO SUCH PAGE (SINTRAN 022B) AFTER it
        /// has already started and drawn its screen, which reads like a fault deep inside the
        /// program rather than a missing operator step. Measured on LED-FORTRAN-A01 2026-08-27.
        /// </para>
        /// <para>
        /// The equivalent knob on the microword lane is the ND500_OPEN_FILE environment
        /// variable in Nd500UCSintranBootTests.cs. Here it is a parameter instead, so the
        /// command that ran is visible in the fixture and in the transcript rather than in
        /// whatever environment the run happened to have.
        /// </para>
        /// </param>
        // -----------------------------------------------------------------
        // B12 - WHAT IS IN `B-44` WHEN SINTRAN ANSWERS MON 50B WITH 153B?
        //
        // Five ticks of static carving (PLAN.md, B12) took this from "17 emitters across three
        // segments" down to ONE expression, and then stopped for want of a measurement. The
        // deciding test, in 030-S3SM5:
        //
        //   066064  LDA ,B -44           ; A := the field
        //   066065  JAZ 60 -> 066145     ; GLAPP. A == 0 takes the 153B arm
        //   066066  JPL I 65 -> 062205   ; A != 0 -> EMCTX, carry on
        //   ...
        //   066147  SAA 153              ; the ONLY `SAA 153` in the whole segment
        //
        // and the segment's ONLY write to that field, a two-level fetch through a pointer:
        //
        //   152160  LDX ,B -11           ; X := mem[B-11]
        //   152161  LDA ,X 41            ; A := mem[X+41]
        //   152162  STA ,B -44           ; mem[B-44] := A
        //
        // WHY THIS IS A PROBE AND NOT MORE READING. Naming the field from the symbol tables does
        // not work: offset -44 is shared by PECH7, SCRXR, ERRC2 and SHEAD in N500-SYMBOLS alone,
        // and -11 by seven more. An offset only means something together with the record type B
        // points at, so naming it means carving the System Monitor's datafield layout - a large
        // speculative job to answer what one armed run reads straight off.
        //
        // DiagPcWatch records the registers BEFORE the instruction executes, so:
        //   at 0o66065  (GLAPP)  A IS mem[B-44]            <-- THE ANSWER
        //   at 0o152161          X IS mem[B-11]            <-- the pointer it came through
        //   at 0o152162          A IS the value being stored, X still the pointer
        //
        // 0o66126 = 0x6C56 CROSS-CHECKS AGAINST THE SYMBOL TABLE - SYMBOLS L07 l07-kallsyms.txt
        // line 5883 reads `0x6C56 T SACLE`. That agreement is what says the carve's octal was
        // read at the right radix. Getting a radix wrong dumps a different routine that still
        // reads plausibly, which has already happened twice on this work.
        //
        // NO PIL FILTER, DELIBERATELY, AND THE LOG CAP IS RAISED TO PAY FOR IT. MON 50B does not
        // run on level 12: MP-P2-N500.NPL:137332 gates the driver on L12MIN=500..L12MAX=523, and
        // 50B falls through `GO NORMMC` to `CALL 5RRTWT`, which wakes the ND-500 System Monitor
        // PROCESS. The level this runs on is therefore not known in advance, and filtering on a
        // guessed level would select against the very hits being looked for. DiagPcWatchPil's own
        // remarks warn that the 60-entry default log then fills with same-address noise from
        // another level - so the budget is made big enough that post-filtering on the RECORDED
        // PIL still leaves every real sample, rather than guessing a filter up front.
        // -----------------------------------------------------------------
        private static void ArmSacleB44Watch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchLogMax = 4000;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C56, "SACLE-entry@0o66126");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C35, "GLAPP-JAZ A=mem[B-44]@0o66065");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C36, "arm-NONZERO EMCTX@0o66066");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C65, "arm-ZERO to153B@0o66145");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C67, "SAA-153@0o66147");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xD470, "B44W LDX B-11@0o152160");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xD471, "B44W LDA X+41 X=ptr@0o152161");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xD472, "B44W STA B-44 A=value@0o152162");
        }

        /// <summary>
        /// Print the B12 <c>B-44</c> watch table, its self-check and every recorded hit.
        /// </summary>
        /// <remarks>
        /// Called from <c>TearDown</c> so it prints whatever the test did - passed, failed, or
        /// left early through one of the runner's <c>Assert.Pass</c> captures. A probe that only
        /// prints on the happy path answers "not armed" and "armed and never hit" with the same
        /// silence, and DIAGNOSTICS.md records three separate zeros from this project that each
        /// meant something different for exactly that reason.
        /// <para><b>The self-check</b></para>
        /// Two invariants hold by construction, because these addresses are not independent:
        ///  - <c>GLAPP-JAZ == arm-ZERO + arm-NONZERO</c> - a conditional branch takes exactly one arm.
        ///  - <c>arm-ZERO == SAA-153</c> - <c>066145</c>..<c>066147</c> is straight-line code with
        ///    no branch between them.
        /// A table that breaks either one is measuring something other than what it names - most
        /// likely another segment's code at the same 16-bit address - and must not be quoted.
        /// </remarks>
        private static void ReportSacleB44Watch()
        {
            if (RetroCore.CPU.ND100.CpuND100.DiagPcWatchCount == 0) return;

            // Only report the arm set this method describes. The watch is ONE global 8-slot
            // table shared by every arm set in this tree, so a name lookup that misses means
            // some other probe is armed and this reporter has nothing to say about it.
            long HitsOf(string name)
            {
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagPcWatchCount; i++)
                    if (RetroCore.CPU.ND100.CpuND100.DiagPcWatchName[i] == name)
                        return RetroCore.CPU.ND100.CpuND100.DiagPcWatchHits[i];
                return -1;   // negative poisons the sum, so a rename surfaces as INCONSISTENT
            }

            long jaz = HitsOf("GLAPP-JAZ A=mem[B-44]@0o66065");
            if (jaz < 0) return;   // a different arm set owns the table

            TestContext.Out.WriteLine("----- B12 PC watch: SACLE / B-44 (PIL filter OFF) -----");
            for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagPcWatchCount; i++)
                TestContext.Out.WriteLine(
                    $"  {RetroCore.CPU.ND100.CpuND100.DiagPcWatchName[i],-38}"
                    + $" @0o{Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagPcWatchList[i], 8)}"
                    + $"  hits={RetroCore.CPU.ND100.CpuND100.DiagPcWatchHits[i]}");

            long zero = HitsOf("arm-ZERO to153B@0o66145");
            long nonzero = HitsOf("arm-NONZERO EMCTX@0o66066");
            long saa = HitsOf("SAA-153@0o66147");
            bool ok = jaz == zero + nonzero && zero == saa;
            TestContext.Out.WriteLine(
                $"  INVARIANT jaz={jaz} zero={zero} nonzero={nonzero} saa153={saa}"
                + (ok ? "  [consistent]"
                      : "  *** INCONSISTENT - DO NOT QUOTE ANY CELL OF THIS TABLE ***"));

            // State WHICH kind of empty this is. "Armed and never hit" is a real result about the
            // ND-100 - it would mean SACLE is not on our MON 50B path at all - and it must not be
            // confused with a probe that was never armed.
            if (jaz == 0)
                TestContext.Out.WriteLine(
                    "  ARMED AND NEVER HIT: GLAPP was not executed in this run, so this run says"
                    + " NOTHING about the value at B-44 - it says SACLE was not reached.");

            TestContext.Out.WriteLine(
                $"  ----- {RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog.Count} hits with registers"
                + $" (cap {RetroCore.CPU.ND100.CpuND100.DiagPcWatchLogMax}) -----");
            for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog.Count; i++)
                TestContext.Out.WriteLine("    " + RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog[i]);
        }
        private string _logWatchDeferred;   // ND100_LOGWATCH text held until the RUN step (ND100_LOGWATCH_AT_RUN=1)

        /// <summary>
        /// MEASURED run cost per domain fixture: expected wall clock, and how often the run
        /// reproduces its result. Printed at the start of every domain run.
        ///
        /// <para>WHY THIS IS CODE AND NOT A DOCUMENT. Both numbers here were measured, written
        /// into a plan, and then re-measured by hand in a later session because nothing carried
        /// them. The 2026-09-21 friction review found the same decay in DIAGNOSTICS.md and
        /// SOURCES.md - hand-maintained files went stale in two days - so the rule adopted was
        /// "prefer things that fail loudly when they fall out of date". A wrong number here is
        /// visible on every single run.</para>
        ///
        /// <para>What it is FOR, concretely: a 35-minute fixture that reproduces 5 times in 8
        /// must be budgeted and re-run differently from a 2.5-minute one that always
        /// reproduces. Without that, a run gets abandoned as "hung" when it is merely slow, or
        /// a single non-reproducing run gets root-caused as a finding
        /// (memory `one-run-is-a-sample-not-a-fact`).</para>
        ///
        /// <para>Keys are matched case-insensitively against the `domain` argument. An unknown
        /// domain prints "not measured yet" rather than a guess - an invented cost is worse
        /// than none.</para>
        /// </summary>
        private static readonly (string Domain, string WallClock, string Reproduces, string Note)[] DomainRunCost =
        {
            // domain            wall clock    reproduces    note
            ("nc-a06",           "~2.5 min",   "reliable",   "banner + 6-line session + compile; the cheapest two-lane diff on the board"),
            ("linker-b01",       "~35 min",    "5 of 8",     "two symptoms when it does not: runIdx=-1 timeout, runIdx=1 no banner"),
            ("convert-dom-a03",  "~3 min",     "reliable",   "needs the CONVDOM-REG pack; the default pack fails on BOTH lanes"),
            ("cpu-stat",         "~2 min",     "reliable",   "short, no console input"),
        };

        /// <summary>
        /// Prints the measured cost of this fixture, so a caller (human or loop) can budget the
        /// wait instead of guessing. See <see cref="DomainRunCost"/> for why this lives in code.
        /// </summary>
        private void FlushRunCost(string domain, string tag)
        {
            foreach (var row in DomainRunCost)
            {
                if (string.Equals(row.Domain, domain, StringComparison.OrdinalIgnoreCase))
                {
                    Flush($"[{tag}] RUN COST (measured): {row.WallClock}, reproduces {row.Reproduces} - {row.Note}");
                    return;
                }
            }
            Flush($"[{tag}] RUN COST: '{domain}' not measured yet - time this run and add it to DomainRunCost.");
        }

        private void RunDomainUnderRealSintran(
            string domain, string expectMarker, string tag, string[]? prePlaceCommands = null,
            string[]? inputs = null, string[]? sessionInputs = null, string? sessionPrompt = null,
            string[]? monitorCommands = null, bool sessionWaitForPromptText = false,
            Action? sessionAction = null, bool typeAheadInputsAfterRun = false,
            bool sessionPacedOnPromptText = false)
        {
            // What this run is expected to COST, before it starts - see DomainRunCost.
            FlushRunCost(domain, tag);

            // ── INSTRUMENTS ARMED FOR A LANE THEY CANNOT SERVE.
            // The worst failure mode in this harness is an instrument that is armed, produces
            // nothing because it does not exist on the running lane, and is then read as a
            // measurement: "the address never executed", "no page faults were posted". That has
            // happened three times in a month (RetroCore e4d986a9a, 3d410d50b, and the
            // ND500_SEGDESC_PSN probe aimed at the microword lane, which has no functional
            // bridge). Printing it costs one line and converts silence into a statement.
            {
                // THE BANNER MUST USE THE SAME TEST AS THE ATTACH, or it lies about the lane.
                // It read `!= null` while the attach above reads `!string.IsNullOrEmpty`, so an
                // EMPTY value ran the FUNCTIONAL engine and printed "LANE: Microword" - measured
                // 2026-09-24, and it also fed the wrong lane to ArmedButUnavailable, which then
                // warns about the wrong instruments. A false lane banner is the mirror of the
                // silence this banner exists to prevent, and just as believable.
                // (`$env:X=''` in PowerShell sets an EMPTY string, it does not remove the
                // variable - which is how an ordinary "unset it" produced the wrong lane.)
                var lane = !string.IsNullOrEmpty(
                        Environment.GetEnvironmentVariable("RETROCORE_ND500_MICROWORD_CS"))
                    ? RetroCore.CPU.ND100.Diagnostics.InstrumentLane.Microword
                    : RetroCore.CPU.ND100.Diagnostics.InstrumentLane.Functional;
                Flush($"[{tag}] LANE: {lane}");
                foreach (string warn in RetroCore.CPU.ND100.Diagnostics.InstrumentRegistry.ArmedButUnavailable(lane))
                {
                    Flush($"[{tag}] INSTRUMENT WILL BE SILENT: {warn}");
                }
            }

            // ── MPM5 SHARED-RAM WATCH [ND100_MPMWATCH=<startHexByte>[:<lenHex>[:R[:<capDecimal>]]]].
            // The shared message RAM between the ND-100 and the ND-500 is a TracingRam, and its
            // ring stamps every access with the ND-100 PC - so this answers "WHO WROTE THIS CELL"
            // across the bridge, which neither CpuND100.DiagMemWatchAddr (ND-100 MAIN memory, in
            // words) nor the ND-500 physical watch can do: the message lives in the interface's
            // own device RAM, a third memory. That mismatch sent one investigation at the wrong
            // instrument entirely [2026-09-21].
            //
            // THE WINDOW IS AN ND-100 PHYSICAL BYTE ADDRESS - the same unit the MESSBUFF arming
            // elsewhere in this file uses, and the unit the SWMSG field addresses are quoted in
            // (base 0x420D30, field N at +N*2; so SWPST 0o103 is 0x420DB6 and the STATE field
            // 0o36 is 0x420D6C).
            // Writes only by default: a read flood will flush the ring and hide the one write you
            // came for. Append ":R" to include reads.
            // AIM IT WIDE ENOUGH. A window that stops short of the field reports silence that
            // reads as "nobody writes it" - this project has made that exact mistake twice, on
            // the OFT/BPOOL watch and on the pre-existing 0x420E00 MESSBUFF window, which sits
            // ABOVE the SWMSG header and would never have shown a STATE write.
            {
                // ── ND-100 ENTRY WATCH [ND100_ENTRYWATCH=<octalLo>-<octalHi>], independent of
                // the code grab. Records the PC control came FROM each time it enters the range,
                // plus L/X/B, keeping the FIRST entries (the call) and the LAST (resumes).
                // Built for "who called ENT0" and now aimed at a different question entirely:
                // which call site passes the failing STATE literal. A caller question needs a
                // caller instrument, not another memory watch. [2026-09-24]
                string ew = Environment.GetEnvironmentVariable("ND100_ENTRYWATCH");
                if (!string.IsNullOrWhiteSpace(ew) && ew.Contains('-'))
                {
                    string[] eb = ew.Split('-');
                    RetroCore.CPU.ND100.CpuND100.DiagEntryWatchLo =
                        (ushort)Convert.ToUInt32(eb[0].Trim(), 8);
                    RetroCore.CPU.ND100.CpuND100.DiagEntryWatchHi =
                        (ushort)Convert.ToUInt32(eb[1].Trim(), 8);
                    // The entry watch rides on the same gate as the register snapshot.
                    RetroCore.CPU.ND100.CpuND100.DiagCaptureRegs = true;
                    string fo = Environment.GetEnvironmentVariable("ND100_ENTRYWATCH_FRAMEWORD");
                    if (!string.IsNullOrWhiteSpace(fo))
                        RetroCore.CPU.ND100.CpuND100.DiagEntryFrameOffset = short.Parse(fo.Trim());
                    // ND100_ENTRYWATCH_WORD=1 also records the raw instruction word at the landing
                    // PC, read through the page table live at the hit. An end-of-run ND100_CODEDUMP
                    // reads a DIFFERENT overlay and cannot confirm what the watch saw - see
                    // CpuND100.DiagEntry.Word for the run that proved it.
                    RetroCore.CPU.ND100.CpuND100.DiagEntryCaptureWord =
                        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ND100_ENTRYWATCH_WORD"));
                    // ND100_ENTRYWATCH_INSTR=<fromDecimal>-<toDecimal> keeps only the hits inside
                    // that instruction window. A shared logical address can take thousands of hits
                    // from other overlays and wrap the ring past the one occurrence being asked
                    // about - see CpuND100.DiagEntryWatchFromInstr for the run that forced this.
                    // ND100_ENTRYWATCH_FROMPC=<octal> records ONLY hits arriving from that PC. With
                    // a wide range this names the live target of one call - see
                    // CpuND100.DiagEntryWatchFromPc.
                    string ewf = Environment.GetEnvironmentVariable("ND100_ENTRYWATCH_FROMPC");
                    if (!string.IsNullOrWhiteSpace(ewf))
                        RetroCore.CPU.ND100.CpuND100.DiagEntryWatchFromPc =
                            (ushort)Convert.ToUInt32(ewf.Trim(), 8);
                    // ND100_ENTRYWATCH_TRACE=<n> records the next n executed PCs after each of the
                    // first few hits, so one run walks a routine through the LIVE overlay instead
                    // of one 2.5-minute run per instruction.
                    // ND100_ENTRYWATCH_B=<octal> keeps only hits in that frame. One logical address
                    // belongs to several overlays here, and the busy ones wrap the ring past the
                    // rows that matter - see CpuND100.DiagEntryWatchB.
                    string ewb = Environment.GetEnvironmentVariable("ND100_ENTRYWATCH_B");
                    if (!string.IsNullOrWhiteSpace(ewb))
                        RetroCore.CPU.ND100.CpuND100.DiagEntryWatchB =
                            (ushort)Convert.ToUInt32(ewb.Trim(), 8);
                    string ewt = Environment.GetEnvironmentVariable("ND100_ENTRYWATCH_TRACE");
                    if (!string.IsNullOrWhiteSpace(ewt))
                    {
                        int tlen = int.Parse(ewt.Trim());
                        RetroCore.CPU.ND100.CpuND100.DiagEntryTraceLen = tlen;
                        RetroCore.CPU.ND100.CpuND100.DiagEntryTrace =
                            new ushort[RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSlots][];
                        for (int t = 0; t < RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSlots; t++)
                            RetroCore.CPU.ND100.CpuND100.DiagEntryTrace[t] = new ushort[tlen];
                        RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSteps =
                            new int[RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSlots];
                        // ND100_ENTRYWATCH_PRETRACE=<n> also keeps the n PCs executed BEFORE each
                        // traced hit - "how did control get here", which no carved listing can
                        // answer for a writer in resident SINTRAN.
                        string ewp = Environment.GetEnvironmentVariable("ND100_ENTRYWATCH_PRETRACE");
                        if (!string.IsNullOrWhiteSpace(ewp))
                        {
                            int plen = int.Parse(ewp.Trim());
                            RetroCore.CPU.ND100.CpuND100.DiagEntryPreTraceLen = plen;
                            RetroCore.CPU.ND100.CpuND100.DiagEntryPreTrace =
                                new ushort[RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSlots][];
                            for (int t = 0; t < RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSlots; t++)
                                RetroCore.CPU.ND100.CpuND100.DiagEntryPreTrace[t] = new ushort[plen];
                            RetroCore.CPU.ND100.CpuND100.DiagEntryPreTraceSteps =
                                new int[RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSlots];
                        }
                    }
                    string ewi = Environment.GetEnvironmentVariable("ND100_ENTRYWATCH_INSTR");
                    if (!string.IsNullOrWhiteSpace(ewi) && ewi.Contains('-'))
                    {
                        string[] wb = ewi.Split('-');
                        RetroCore.CPU.ND100.CpuND100.DiagEntryWatchFromInstr = long.Parse(wb[0].Trim());
                        RetroCore.CPU.ND100.CpuND100.DiagEntryWatchToInstr = long.Parse(wb[1].Trim());
                    }
                    Flush($"[{tag}] ENTRYWATCH ARMED on ND-100 PC 0o{eb[0].Trim()}..0o{eb[1].Trim()}"
                        + (RetroCore.CPU.ND100.CpuND100.DiagEntryFrameOffset != 0
                            ? $" (also reading [B{RetroCore.CPU.ND100.CpuND100.DiagEntryFrameOffset}])" : "")
                        + (RetroCore.CPU.ND100.CpuND100.DiagEntryCaptureWord
                            ? " (also reading the instruction word at the landing PC)" : "")
                        + (RetroCore.CPU.ND100.CpuND100.DiagEntryWatchB != 0
                            ? $" (ONLY frame B=0o{Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagEntryWatchB, 8)})"
                            : "")
                        + (RetroCore.CPU.ND100.CpuND100.DiagEntryWatchFromPc != 0
                            ? $" (ONLY hits arriving from 0o{Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagEntryWatchFromPc, 8)})"
                            : "")
                        + (RetroCore.CPU.ND100.CpuND100.DiagEntryWatchToInstr != 0
                            ? $" (ONLY instructions {RetroCore.CPU.ND100.CpuND100.DiagEntryWatchFromInstr}"
                              + $"..{RetroCore.CPU.ND100.CpuND100.DiagEntryWatchToInstr}"
                              + " - hits outside the window are NOT counted)" : ""));
                }

                string mpm = Environment.GetEnvironmentVariable("ND100_MPMWATCH");
                if (!string.IsNullOrWhiteSpace(mpm) && _nd500if?.MpmTrace != null)
                {
                    string[] parts = mpm.Split(':');
                    uint start = Convert.ToUInt32(parts[0].Trim(), 16);
                    uint len = parts.Length > 1 && parts[1].Trim().Length > 0
                        ? Convert.ToUInt32(parts[1].Trim(), 16) : 0x200u;
                    bool reads = parts.Length > 2 && parts[2].Trim().Equals("R", StringComparison.OrdinalIgnoreCase);
                    // CAPACITY MATTERS AS MUCH AS THE WINDOW. The ring keeps the LAST N records,
                    // and the events worth catching here - a segment CONNECT, a STATE stamp - happen
                    // EARLY, so a ring that wraps loses exactly them and then reports silence that
                    // reads as "nobody writes it". Measured 2026-09-21: a 0x100-byte window over the
                    // SWMSG header recorded 36454 writes against a capacity of 8192. Fourth element
                    // of the knob, default deliberately large.
                    int cap = 200000;
                    if (parts.Length > 3 && int.TryParse(parts[3].Trim(), out int capParsed) && capParsed > 0)
                        cap = capParsed;
                    _nd500if.MpmTrace.SetCapacity(cap);
                    _nd500if.MpmTrace.EnableWindow(start, len);
                    _nd500if.MpmTrace.CaptureReads = reads;
                    // TURN ON THE REGISTER SNAPSHOT (2026-09-22). The PC answers "who wrote this
                    // cell"; it cannot answer "where did the value come from", and for a
                    // block-copy loop like ENT0 those are different questions - it writes the
                    // whole descriptor record without deciding any byte of it. X and B are the
                    // only address registers on the ND-100, so the copy SOURCE is in one of them.
                    // Gated at the CPU so the instruction loop pays nothing on runs that do not
                    // arm this watch.
                    RetroCore.CPU.ND100.CpuND100.DiagCaptureRegs = true;

                    // ── AT-THE-MOMENT CODE CAPTURE [ND100_CODEGRAB_AT=<hexByteAddr>[:<octalPcLow>-<octalPcHigh>]]
                    // Takes the ND100_CODEDUMP regions AT the instant of a write to that address
                    // instead of at end of run. SINTRAN overlays code, so "what is at 0o34317 now"
                    // and "what was at 0o34317 when ENT0 ran" are different questions, and only the
                    // second one can name ENT0's caller. The optional PC range fires the grab only
                    // while a chosen routine is the writer - without it the first writer to touch
                    // the cell wins, and on this cell that is a zero-fill loop, not ENT0.
                    string grabAt = Environment.GetEnvironmentVariable("ND100_CODEGRAB_AT");
                    if (!string.IsNullOrWhiteSpace(grabAt))
                    {
                        string[] gparts = grabAt.Split(':');
                        uint gAddr = Convert.ToUInt32(gparts[0].Trim(), 16);
                        uint pcLo = 0, pcHi = 0xFFFF;
                        if (gparts.Length > 1 && gparts[1].Contains('-'))
                        {
                            string[] rng = gparts[1].Split('-');
                            pcLo = Convert.ToUInt32(rng[0].Trim(), 8);
                            pcHi = Convert.ToUInt32(rng[1].Trim(), 8);
                        }
                        // ENTRY WATCH over the same PC range: "who fell INTO this routine, and
                        // from where". A PC ring cannot answer that here - ENT0 copies a large
                        // block, so even 8192 entries held only its own loop (1637 iterations).
                        if (pcHi != 0xFFFF)
                        {
                            RetroCore.CPU.ND100.CpuND100.DiagEntryWatchLo = (ushort)pcLo;
                            RetroCore.CPU.ND100.CpuND100.DiagEntryWatchHi = (ushort)pcHi;
                        }
                        bool grabbed = false;
                        // ND100_CODEGRAB_UNATTRIBUTED=1 narrows the grab to writes whose performer
                        // the trace could not prove. ND100_CODEGRAB_WRITER=<name> narrows it to a
                        // NAMED writer (nd500-cpu, servicer, nd100-cpu, ...), which is what you
                        // want once the writers are identified - the unattributed filter goes
                        // stale the moment a path gets a name. [2026-09-24]
                        bool grabUnattributedOnly = !string.IsNullOrWhiteSpace(
                            Environment.GetEnvironmentVariable("ND100_CODEGRAB_UNATTRIBUTED"));
                        string grabWriter = Environment.GetEnvironmentVariable("ND100_CODEGRAB_WRITER");
                        // ND100_CODEGRAB_VALUE=<hex> requires the write to store this value. A
                        // cell written several times by different code needs this: the FIRST
                        // matching write is rarely the interesting one, and one-shotting on it
                        // silently answers about the wrong store. [2026-09-24: the nd500-cpu
                        // filter alone caught the zeroing clebi, not the putbi block.]
                        string grabValueRaw = Environment.GetEnvironmentVariable("ND100_CODEGRAB_VALUE");
                        int grabValue = string.IsNullOrWhiteSpace(grabValueRaw)
                            ? -1 : Convert.ToInt32(grabValueRaw.Trim(), 16);
                        _nd500if.MpmTrace.TriggerAddr = gAddr;
                        _nd500if.MpmTrace.OnTriggerWrite = (addr, val, packedPc, writer) =>
                        {
                            if (grabbed) return;                       // one shot - the handler owns this
                            // ONLY THE UNNAMED WRITES, when asked. Without this the hook fires on
                            // the FIRST write to the cell, which on a descriptor byte is the
                            // zero-fill - already a proven nd100-cpu store, and not the one being
                            // hunted. Measured 2026-09-23: the first stack capture named STA and
                            // was about the wrong write entirely.
                            if (grabUnattributedOnly
                                && writer != RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterUnattributed)
                                return;
                            if (grabValue >= 0 && val != (uint)grabValue)
                                return;
                            if (!string.IsNullOrWhiteSpace(grabWriter)
                                && !string.Equals(RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.WriterName(writer),
                                                  grabWriter, StringComparison.OrdinalIgnoreCase))
                                return;
                            uint pc = packedPc & 0xFFFF;
                            if (pc < pcLo || pc > pcHi) return;         // the ND-100 is not in the range we want
                            grabbed = true;
                            // THE ND-500 INSTRUCTION TRAIL AND THE BLOCK AROUND THE STORE.
                            // GetRecentInstructionAddresses is always-on and already in the CPU,
                            // so this needs no new instrument - and it reads FORWARD-correctly
                            // where a backwards disassembly cannot: ND-500 instructions are
                            // variable length, so "the 16 bytes before P" cannot be decoded
                            // without knowing where an instruction starts. The trail knows,
                            // because the CPU executed them. [2026-09-24, hunting what sets I2]
                            if (_nd500cpu != null)
                            {
                                uint[] nd500Trail = _nd500cpu.GetRecentInstructionAddresses(24);
                                var nb = new System.Text.StringBuilder();
                                nb.Append("[CODEGRAB] ND-500 instruction trail, NEWEST first:\n");
                                var d500 = _nd500cpu.disassembler;
                                for (int k = 0; k < nd500Trail.Length; k++)
                                {
                                    if (nd500Trail[k] == 0) continue;
                                    nb.Append($"  P=0x{nd500Trail[k]:X8}");
                                    if (d500 != null)
                                    {
                                        try { nb.Append("  ").Append(d500.DisassembleSingleInstruction(nd500Trail[k])); }
                                        catch (Exception dex) { nb.Append("  <disassembly failed: ").Append(dex.GetType().Name).Append('>'); }
                                    }
                                    nb.Append('\n');
                                }
                                Flush(nb.ToString());
                            }

                            // THE MANAGED STACK AT THE WRITE names the code path outright, which
                            // is the one thing no amount of reading the guest can give. This hook
                            // runs ON the writing thread, inside the write, so this IS the path.
                            // Used 2026-09-23 to find the write path that the writer-identity
                            // markers had not yet covered - grepping for candidates had already
                            // produced two wrong guesses.
                            Flush("[CODEGRAB] managed stack at this write:\n"
                                + Environment.StackTrace);
                            Flush($"[CODEGRAB] firing at write 0x{addr:X6} = 0x{val:X2} while the ND-100 was"
                                + $" EXECUTING 0o{Convert.ToString(pc, 8)} (that is NOT a claim about who"
                                + " performed the write) - reading the code the machine has RIGHT NOW");

                            // THE PC TRAIL - how we got here. Printed oldest-first with runs
                            // collapsed as `xN`, because ENT0 is a tight loop and 200 repeats of
                            // its five words would push the APPROACH out of view, which is the
                            // only part that names the caller. Collapsing a RUN loses nothing:
                            // the count is kept, so the loop is still visible as a loop.
                            ushort[] trail = RetroCore.CPU.ND100.CpuND100.DiagPcTrail();
                            var tb = new System.Text.StringBuilder();
                            tb.Append($"[CODEGRAB] PC trail, oldest first ({trail.Length} of "
                                + $"{RetroCore.CPU.ND100.CpuND100.DiagPcRingCount} seen):\n  ");
                            // COLLAPSE REPEATING CYCLES, not just adjacent duplicates. The first
                            // cut of this collapsed only equal neighbours, and a 256-entry ring
                            // printed 51 verbatim copies of ENT0's five-word loop - unreadable,
                            // and it hid the approach entirely. A run of a PERIOD is still one
                            // fact ("this loop went round N times"), and the count is kept, so
                            // collapsing loses nothing and makes the boundary visible.
                            int ti = 0;
                            while (ti < trail.Length)
                            {
                                int period = 0, reps = 0;
                                for (int p = 1; p <= 8 && ti + 2 * p <= trail.Length; p++)
                                {
                                    bool same = true;
                                    for (int k = 0; k < p && same; k++)
                                        same = trail[ti + k] == trail[ti + p + k];
                                    if (!same) continue;
                                    int r = 2;
                                    while (ti + (r + 1) * p <= trail.Length)
                                    {
                                        bool more = true;
                                        for (int k = 0; k < p && more; k++)
                                            more = trail[ti + k] == trail[ti + r * p + k];
                                        if (!more) break;
                                        r++;
                                    }
                                    period = p; reps = r; break;   // smallest period wins
                                }
                                if (period > 0)
                                {
                                    tb.Append(" (");
                                    for (int k = 0; k < period; k++)
                                        tb.Append(k == 0 ? "0o" : " 0o").Append(Convert.ToString(trail[ti + k], 8));
                                    tb.Append(")x").Append(reps);
                                    ti += period * reps;
                                }
                                else
                                {
                                    tb.Append(" 0o").Append(Convert.ToString(trail[ti], 8));
                                    ti++;
                                }
                            }
                            Flush(tb.ToString());

                            // THE ENTRIES - this is the one that can actually name the caller.
                            long entryTotal = RetroCore.CPU.ND100.CpuND100.DiagEntryCount;
                            var eb = new System.Text.StringBuilder();
                            // THE FIRST ENTRIES ANSWER "WHO CALLED"; the last ones answer "what
                            // kept interrupting". Landing mid-routine is a RESUME, not a call.
                            eb.Append($"[CODEGRAB] FIRST entries into the watched PC range "
                                + $"(of {entryTotal} seen) - a call lands at the routine's START:\n");
                            var firsts = RetroCore.CPU.ND100.CpuND100.DiagEntryFirst;
                            int nFirst = (int)Math.Min(entryTotal, firsts.Length);
                            for (int k = 0; k < nFirst; k++)
                                eb.Append(FormatEntry(firsts[k]));
                            eb.Append($"[CODEGRAB] LAST entries (the ring) - repeats here are resumes:\n");
                            var entries = RetroCore.CPU.ND100.CpuND100.DiagEntries();
                            for (int k = 0; k < entries.Length && k < 4; k++)
                                eb.Append(FormatEntry(entries[k]));
                            Flush(eb.ToString());

                            DumpNd100Code("at-write");
                        };
                        Flush($"[{tag}] CODEGRAB ARMED at 0x{gAddr:X6}"
                            + (pcLo == 0 && pcHi == 0xFFFF
                                ? " (whatever the ND-100 is executing)"
                                : $" while the ND-100 is EXECUTING 0o{Convert.ToString(pcLo, 8)}..0o{Convert.ToString(pcHi, 8)}"
                                  + " - a filter on what the CPU is running, not on who writes"));
                    }
                    Flush($"[{tag}] MPMWATCH ARMED: ND-100 phys bytes 0x{start:X6}..0x{start + len - 1:X6}"
                        + $" ({(reads ? "reads+writes" : "writes only")}, capacity {cap})"
                        + " [X/B/A/L snapshot ON - a row with no X= was not captured, it does not mean zero]");
                }
                else if (!string.IsNullOrWhiteSpace(mpm))
                {
                    // SAY SO WHEN THE KNOB IS IGNORED (2026-09-22). Setting ND100_MPMWATCH and
                    // getting a clean pass with no MPM section at all is indistinguishable from
                    // "armed, and nobody wrote the cell" - and the second reading is the one a
                    // person takes, because the run succeeded. That happened today: the knob was
                    // set on a test that never reaches this helper, and the silence looked like a
                    // measurement. A knob that can be ignored must say when it is.
                    Flush($"[{tag}] MPMWATCH NOT ARMED although ND100_MPMWATCH='{mpm}' is set: "
                        + "the ND-500 interface has no MpmTrace on this path. Nothing was watched - "
                        + "an empty result below is about the harness, not the machine.");
                }
            }


            // LOGICAL write watch, same format as the Octobus lane's RETROCORE_ND5000_LOGWATCH:
            //   ND100_LOGWATCH=<logicalOctal>[:<pil>[:<maxRows>]]  (see CpuND100.DiagLogWatchAddr)
            // Armed here for NC-A06's UECOM: the kernel command buffer 144744B is overwritten by
            // two return addresses between the upper-case loop and the decoder's OPEN. [2026-09-09]
            {
                // ND100_LOGWATCH_AT_RUN=1 defers the arming to the RUN step: a watched cell in
                // monitor-level frame space (144744B) is written constantly during the boot, and
                // arming it from the start slowed run 13 into a timeout at @nd-500.
                string logWatchEnv = Environment.GetEnvironmentVariable("ND100_LOGWATCH");
                _logWatchDeferred = Environment.GetEnvironmentVariable("ND100_LOGWATCH_AT_RUN") == "1" ? logWatchEnv : null;
                if (!string.IsNullOrEmpty(logWatchEnv) && _logWatchDeferred == null)
                {
                    string[] lwParts = logWatchEnv.Split(':');
                    RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr = Convert.ToUInt32(lwParts[0], 8);
                    // An empty field means "any" / "default" - "144744::400" is a natural way to write it
                    // and Convert.ToInt32("") throws (cost one boot, 2026-09-09).
                    RetroCore.CPU.ND100.CpuND100.DiagLogWatchPil =
                        lwParts.Length > 1 && lwParts[1].Length > 0 ? Convert.ToInt32(lwParts[1], 10) : -1;
                    if (lwParts.Length > 2 && lwParts[2].Length > 0)
                        RetroCore.CPU.ND100.CpuND100.DiagLogWatchMax = Convert.ToInt32(lwParts[2], 10);
                    // ND100_LOGWATCH_VAL=<octal> records only writes of that exact word, and
                    // ND100_LOGWATCH_VAL=nz only NON-ZERO writes. The row cap is a first-N cap,
                    // so without this a cell that is zero-filled during the boot spends the whole
                    // budget before the interesting write happens - see DiagLogWatchValue.
                    string lwVal = Environment.GetEnvironmentVariable("ND100_LOGWATCH_VAL");
                    RetroCore.CPU.ND100.CpuND100.DiagLogWatchValue =
                        string.IsNullOrEmpty(lwVal) ? -1
                        : lwVal == "nz" ? -2
                        : Convert.ToInt32(lwVal, 8);
                    RetroCore.CPU.ND100.CpuND100.DiagLogWatchLog.Clear();
                    RetroCore.CPU.ND100.CpuND100.DiagLogWatchHits = 0;
                }
            }

            // ND100_VALFIND=<octal>: record every write of that 16-bit value to ANY address.
            // Answers "where does this number come from" without having to name the cell first.
            {
                string vfEnv = Environment.GetEnvironmentVariable("ND100_VALFIND");
                if (!string.IsNullOrEmpty(vfEnv))
                {
                    RetroCore.CPU.ND100.CpuND100.DiagValFindValue = Convert.ToInt32(vfEnv, 8);
                    RetroCore.CPU.ND100.CpuND100.DiagValFindLog.Clear();
                    RetroCore.CPU.ND100.CpuND100.DiagValFindHits = 0;
                }
            }
            // Start the run with the fake-path counter at zero so the assertion at the end is
            // about THIS run and not about whatever ran before it in the same process.
            RetroCore.CPU.ND500.Sintran.EmulatedMonPathMarker.Reset();

            // B12 probe, OFF unless asked for: RETROCORE_ND500_WATCH=sacle. It costs a linear
            // scan of 8 ushorts per ND-100 instruction, so it is not something to leave armed.
            if (Environment.GetEnvironmentVariable("RETROCORE_ND500_WATCH") == "sacle")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: B12 SACLE / B-44 (S3SM5), PIL filter OFF -----");
                ArmSacleB44Watch();
            }

            // Generic ND-100 PC-watch, OFF unless asked: RETROCORE_ND100_PCWATCH=98DD,... (hex 16-bit
            // PCs, comma/space/semicolon separated). Arms the ND-100 PC hit-counter (with register
            // logging, dumped in TearDown via ReportSacleB44Watch's log dump) at arbitrary addresses -
            // e.g. the SINTRAN-100 412B connect body at 0x98DD (octal 114335) to confirm it EXECUTES
            // during the forwarded 412B and see its input registers. [2026-09-12]
            {
                string _ndpw = Environment.GetEnvironmentVariable("RETROCORE_ND100_PCWATCH");
                if (!string.IsNullOrEmpty(_ndpw))
                {
                    RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
                    // Optional PIL filter (RETROCORE_ND100_PCWATCH_PIL=<n>): a bank-multiplexed
                    // logical PC (e.g. 0x74BA) is shared by an interrupt-level driver and the PIL-1
                    // resident N500 code; without this the driver's thousands of PIL-14 hits fill the
                    // log before the PIL-1 hit we want. -1 (default) = any level. (CONVERT-DOM dig.)
                    {
                        string _pilTxt = Environment.GetEnvironmentVariable("RETROCORE_ND100_PCWATCH_PIL");
                        RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil =
                            (!string.IsNullOrEmpty(_pilTxt) && int.TryParse(_pilTxt, out int _pilN)) ? _pilN : -1;
                    }
                    RetroCore.CPU.ND100.CpuND100.DiagPcWatchLogMax = 4000;
                    RetroCore.CPU.ND100.CpuND100.DiagPcWatchLogMax = 4000;
                    foreach (string _tok in _ndpw.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string _t = _tok.Trim();
                        if (_t.StartsWith("0x") || _t.StartsWith("0X")) _t = _t.Substring(2);
                        if (ushort.TryParse(_t, System.Globalization.NumberStyles.HexNumber,
                                System.Globalization.CultureInfo.InvariantCulture, out ushort _pc))
                            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(_pc, "env-0x" + _pc.ToString("X4"));
                    }
                    TestContext.Out.WriteLine($"----- ND-100 PC WATCH armed from RETROCORE_ND100_PCWATCH={_ndpw} -----");
                }
            }

            _nd500if.RegisterTrace = AppendTrace3022;
            _busFlushedSeq = -1;

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            // ── PRE-PLACE, AT THE SINTRAN PROMPT ──────────────────────────────────────────
            // These run HERE, at "@", and not inside the ND-500 monitor. ENTER-DIRECTORY is a
            // SINTRAN command; typing it at "N500:" reaches the wrong command interpreter and
            // the transcript then shows the loader "missing" for a reason that has nothing to
            // do with the loader. It also has to precede the LIST-FILES below, or that lists a
            // directory the system has not entered yet.
            //
            // Each entry is typed and then waited on with a WIDE prompt set, because
            // ENTER-DIRECTORY answers with its own sub-questions ("DIRECTORY NAME:",
            // "DEVICE NAME:", "UNIT:") one at a time and each is answered by the NEXT entry.
            // Waiting only for "@" would block on the first sub-prompt and be reported a stall.
            if (prePlaceCommands != null)
            {
                for (int i = 0; i < prePlaceCommands.Length; i++)
                {
                    Flush($"=====[ pre-place: '{prePlaceCommands[i]}' ]=====");
                    Step(prePlaceCommands[i], 120_000, "@", ":", "?");
                }
            }

            // 1.1 VERIFY THE DOMAIN IS ON THE PACK - by asking the booted machine, not by trusting
            // the ndtool listing that put it there. LIST-FILES prompts "OUTPUT FILE:"; a bare CR
            // sends the listing to the terminal. If CPU-STAT is absent, PLACE-DOMAIN below will say
            // so too, but this puts the answer in the transcript at the top where it is readable.
            Step($"list-files {domain}", 30_000, "OUTPUT FILE", "@");
            Step("", 30_000, "@");
            string afterList = ConsoleText();
            bool domainListed = afterList.Contains(domain, StringComparison.OrdinalIgnoreCase);
            Flush($"[{tag}] SINTRAN's own LIST-FILES sees {domain}: {domainListed}");

            // SET-AVAILABLE after login and before @nd-500 (Ronny 2026-07-31): without it the
            // ND-500 monitor command is not present and @nd-500 answers "NO SUCH FILE NAME".
            int atAvail = ConsoleLength();
            Type("set-avail");
            Assert.That(RunUntilAny(atAvail, 60_000, "@"), Is.GreaterThanOrEqualTo(0), "set-avail -> @");

            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");

            // The real ND-500 engine goes in here, not in Setup: boot and login are flakier with a
            // CPU thread running, and nothing before RUN needs it (same staging as D4).
            AttachRealCpuNow();
            Flush(Nd500StateLine("after attach (parked)"));

            // ── SWAP FILE ─────────────────────────────────────────────────────────────────
            // MEASURED 2026-08-24, first run of this test: PLACE-DOMAIN answered
            //     > Loading Control Store
            //     > Loading Swapper
            //     > Allocating memory - 7116B pages
            //     SWAPPING SPACE NOT AVAILABLE
            // and RUN then said "NO WELL DEFINED PROGRAM IN MEMORY" - i.e. the domain was never
            // placed, so nothing about CPU-STAT itself had been tested at all.
            //
            // The pack is not missing the file: ndtool shows (SYSTEM)SWAP-FILE:DATA;1 at 2000
            // pages already on it. What the monitor is missing is the DEFINITION - DEFINE-SWAP-FILE
            // (MON 60B subfunction 046B SWFDE) is part of the ND-500 bring-up rhythm and does not
            // survive a boot, and this harness mounts the pack FROM DATA (in-memory), so every run
            // has to do it again. See the bring-up order in the nd-500-bus-interface skill:
            //   SET-UNAVAILABLE -> DEFINE-MEMORY-CONFIGURATION -> GIVE-ND-500-PAGES ->
            //   LOAD-CONTROL-STORE -> DEFINE-SWAP-FILE -> LOAD-SWAPPER -> START-SWAPPER -> SET-AVAILABLE
            //
            // OPEN QUESTION this step also measures: 7116B pages is 3662 decimal, and the swap
            // file holds 2000. If defining it is not enough, the size is the next thing to look
            // at - but one change at a time, and LIST-SWAP-FILE-INFO below prints what the monitor
            // thinks it has rather than leaving us to guess.
            // MEASURED, second run 2026-08-24: answering the "File name:" prompt with the bare name
            // "swap-file" got "NO SUCH FILE NAME", even though ndtool --stat shows the file is real
            // and healthy on this pack: (SYSTEM)SWAP-FILE:DATA, file 35, CONTIGUOUS, 2000 pages,
            // owner SYSTEM, full OWN access. The name is right, so what is wrong is the TYPE the
            // monitor defaults to. The sibling octobus test creates its swap file as
            // "swap-file-0:SWAP" and defines it by the bare name, which only works because the type
            // it defaults to matches - so the ND-500 monitor defaults a swap file to type :SWAP,
            // and this pack's file is :DATA. Give the type explicitly rather than renaming a file
            // that is otherwise correct.
            {
                int atDef = ConsoleLength();
                Flush("=====[ N500: define-swap-file ]=====");
                Type("define-swap-file");
                RunUntilAny(atDef, 60_000, "name", "NAME", "N500:");
                Step("swap-file:data", 120_000, "N500:");

                int atInfo = ConsoleLength();
                Flush("=====[ N500: list-swap-file-info ]=====");
                Type("list-swap-file-info");
                RunUntilAny(atInfo, 60_000, "number", "NUMBER", "N500:");
                Step("0", 60_000, "N500:");
            }

            // ── OPERATOR STEPS AT THE MONITOR PROMPT, BEFORE THE DOMAIN IS PLACED ─────────
            // See the monitorCommands docs above. Each entry is a whole command line typed at
            // "N500:". The transcript is the evidence, so every line is flushed with its own
            // banner - a command that was REJECTED (NO SUCH FILE NAME, ALREADY OPEN, ...) has
            // to be visible, because the failure it causes turns up much later and looks like
            // a bug in the program instead.
            if (monitorCommands != null)
            {
                for (int i = 0; i < monitorCommands.Length; i++)
                {
                    Flush($"=====[ N500: '{monitorCommands[i]}' ]=====");
                    Step(monitorCommands[i], 120_000, "N500:");
                }
            }

            // 1.2 PLACE + RUN. CPU-STAT is a plain domain under SYSTEM, and we are logged in as
            // SYSTEM, so the bare name resolves. RUN's markers are deliberately wide: CPU-STAT's
            // own first identity line ("CPU type"), and the monitor prompt for every way it can
            // come back without running. This never asserts - the path assertions below do.
            // ── WATCH SINTRAN'S PHYSICAL SEGMENT TABLE ────────────────────────────────────
            // MEASURED across runs 4-6: PSTP=0x00035000 is a REAL, POPULATED SINTRAN table
            // (entries 1,2,3,4,6,10), the domain-0 capability table is genuine (segment 1 ->
            // PSN 11/12, segment 31 -> the MON trampoline), and NO other domain has any
            // capabilities at all - so we are reading the right table and CED=0 is right.
            // The table simply has no entries 11/12, which is what the TRAP 46B reports.
            //
            // A zero PST entry behind a VALID capability is the documented swap-in request
            // (ND-05.009.4 4.3). So the open question is no longer "which structure is wrong"
            // but "does SINTRAN ever fill those entries" - and the same trap repeating at the
            // same PC says it does not. Watch the table itself: WRITES ONLY, so a single write
            // to entry 11 or 12 anywhere in the run is impossible to miss.
            //
            // The window is an ND-100 PHYSICAL byte address (that is what MpmTrace takes -
            // 0x00420E00 elsewhere in this file), while PSTP is an ND-500 physical address, so
            // the window base has to be added: 0x420000 + 0x35000. Getting this wrong would
            // produce an empty trace that reads exactly like "SINTRAN never wrote it".
            // ARMED BELOW, NOT HERE: PSTP is set by InstallGuestSegmentTable on the first
            // 3START, which has not happened yet at this point in the dialogue. Arming here
            // would watch address 0 and produce an empty trace that reads exactly like
            // "SINTRAN never wrote the table" - the false negative this project keeps
            // re-learning. See the arm just before RUN.

            Step($"place-domain {domain}", 120_000, "N500:");
            Flush(Nd500StateLine("after PLACE-DOMAIN"));
            // On the microword oracle lane (RETROCORE_ND500_MICROWORD_CS) there is no functional
            // CpuND500 bridge - _microwordAdapter drives the 3022 instead - so _bridge is null and
            // every report it carries is unavailable. Name the lane rather than crash.
            Flush($"[SWAPMAP] InstallSwapperMapping: {_bridge?.LastSwapperMapReport ?? "(microword lane: no functional bridge)"}");
            Flush($"[SWAPMAP] LastProtectionViolation: {_nd500cpu?.LastProtectionViolation ?? "(none)"}");
            Flush($"[SWAPMAP] LastPageFault: {_nd500cpu?.LastPageFault ?? "(none)"}");
            BusDelta("place-domain");

            // ── WATCH SINTRAN'S PHYSICAL SEGMENT TABLE ────────────────────────────────────
            // MEASURED across runs 4-6: PSTP=0x00035000 is a REAL, POPULATED SINTRAN table
            // (entries 1,2,3,4,6,10); the domain-0 capability table is genuine (segment 1 ->
            // PSN 11/12, segment 31 -> the MON trampoline); and NO other domain has ANY
            // capability at all - so we are reading the right table and CED=0 is right. The
            // table simply has no entries 11/12, which is exactly what TRAP 46B reports.
            //
            // A zero PST entry behind a VALID capability is the documented swap-in request
            // (ND-05.009.4 section 4.3). So the question is no longer "which structure is
            // wrong" but "does SINTRAN ever fill those entries" - and the same trap repeating
            // at the same PC says it does not. Watch the table: WRITES ONLY, so one write to
            // entry 11 or 12 anywhere in the run is impossible to miss.
            //
            // The window is an ND-100 PHYSICAL byte address (what MpmTrace takes elsewhere in
            // this file, e.g. 0x00420E00) while PSTP is an ND-500 physical address, so the
            // window base is added. Getting that wrong yields an empty trace that reads
            // exactly like "SINTRAN never wrote it" - state the arming, so a silent watch is
            // never mistaken for a silent table.
            // ── AND DO NOT STEAL THE TRACE FROM AN EXPLICIT ND100_MPMWATCH (2026-09-22). ──
            // There is ONE MpmTrace object. This block used to re-arm it unconditionally, so a run
            // with ND100_MPMWATCH set printed "MPMWATCH ARMED: ... 0x420E50..0x420E5F (reads+writes,
            // capacity 200000)" and then silently replaced the window with the PST one, dropped the
            // capacity to 4096 and turned CaptureReads back OFF. The dump that followed carried the
            // PST window under the label 'raw-mpm', and the armed window produced not one record -
            // which reads exactly like "nothing in the guest ever touches those cells".
            // MEASURED: it cost a full NC-A06 capture aimed at logical 0o141430's words 0o20-0o27.
            // It bites on the MICROWORD lane in particular, because the clobber needs a real
            // _nd500cpu with PSTP set; an earlier run of ND100_MPMWATCH that returned 65812 records
            // was on a lane where this guard never ran, which is why the conflict went unnoticed.
            // The comment above this block warns that an empty trace reads like a silent table -
            // this is that failure, caused by the warning's own neighbour. The explicit knob wins.
            bool _mpmEnvArmed = !string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable("ND100_MPMWATCH"));
            if (_mpmEnvArmed)
            {
                Flush("[PSTWATCH] NOT arming the PST window: ND100_MPMWATCH is set and owns the "
                    + "single MpmTrace. The PST table watch and an explicit MPM watch cannot both "
                    + "run - unset ND100_MPMWATCH to get the PST window back.");
            }
            if (!_mpmEnvArmed && _nd500cpu != null && _nd500cpu.PSTP != 0)
            {
                _nd500if.MpmTrace.SetCapacity(4096);
                _nd500if.MpmTrace.EnableWindow(0x00420000u + _nd500cpu.PSTP, 0x100);
                _nd500if.MpmTrace.CaptureReads = false;
                // REMEMBER WHAT WE AIMED AT. PSTP is sampled ONCE, here, and it is set by
                // InstallGuestSegmentTable on the FIRST 3START - a later process or domain can
                // move it while this window stays on the old base. An empty trace then reads
                // exactly like "SINTRAN never wrote the table" and there is nothing in the
                // output to say otherwise. Keeping the armed value lets the report below turn
                // that silence into a CONTRADICTION instead of an ambiguity.
                _pstWatchArmedPstp = _nd500cpu.PSTP;
                Flush($"[PSTWATCH] ARMED on ND-100 phys 0x{0x00420000u + _nd500cpu.PSTP:X8}+0x100 " +
                      $"(PSTP=0x{_nd500cpu.PSTP:X8}); entry 11 is at +0x{11 * 2:X2}, entry 12 at +0x{12 * 2:X2} (halfword stride)");
            }
            else
            {
                Flush("[PSTWATCH] NOT ARMED - PSTP is still 0 after PLACE-DOMAIN, so no 3START has " +
                      "installed the guest segment table yet. Any 'no PST writes' conclusion below is VOID.");
            }

            // -- THE L1-TABLE WATCH --------------------------------------------------------
            // The 88 identical PS_ADI L1 faults measured on the linkage loader all read the
            // same entry back as ZERO, and "zero" is not the same claim as "never written":
            // PageTableEntry.IsValid is simply PhysicalPFN != 0, so a never-written entry and
            // an entry legitimately holding zero look identical to the walk. This watch is
            // what separates them, and it AIMS ITSELF from the address the failing walk
            // derives, so it cannot be pointed at the wrong table the way PSTWATCH was.
            // It takes the shared ring over from PSTWATCH at the first L1 fault and says so.
            // -- THE MESSAGE-BLOCK WATCH (ND500_WATCH_MSG=1) -------------------------------
            // WHICH FIELDS OF THE FAULT RECORD DOES SINTRAN ACTUALLY READ? Everything about
            // the record is currently argued from what we WRITE. This reads the other end.
            //
            // It settles two open questions at once, and both have bitten before:
            //  1. Does SINTRAN read offset 0o22 - the subtype - at all? Section 14 showed its
            //     level-12 TRAPDECODER never does, but the swapper might. If nothing ever
            //     reads 0o22, the subtype cannot be steering anything and that thread closes.
            //  2. WHICH words does it take the fault address from? The 44B record was MEASURED
            //     to carry the LA at 0o21-0o22 and NOT at 0o17-0o20, proven when SINTRAN
            //     printed the failing reference as "24 10B" - the MMS word decoded as an
            //     address. Our 46B path writes the LA at 0o17-0o20. If SINTRAN reads 0o21-0o22
            //     for a 46B too, it has been handed the segment and status as an address on
            //     every one of the 13,359 faults, and would page in a nonsense page forever.
            //
            // Static window on purpose: both live message blocks (swapper 0x420D30, domain
            // 0x420E30) sit inside 0x420D00..0x420F00, so this needs no aiming and cannot be
            // pointed at the wrong table. Reads are the POINT here, not the denominator.
            // Mutually exclusive with the L1 watch - they share one ring, and section 7's
            // takeover already showed what happens when two watches contend for it.
            bool watchMessage = Environment.GetEnvironmentVariable("ND500_WATCH_MSG") == "1";
            if (watchMessage && _nd500if != null && _nd500if.MpmTrace != null)
            {
                _nd500if.MpmTrace.SetCapacity(65536);
                _nd500if.MpmTrace.Clear();
                _nd500if.MpmTrace.CaptureReads = true;
                _nd500if.MpmTrace.CaptureWrites = true;
                _nd500if.MpmTrace.EnableWindow(0x00420D00, 0x200);
                Flush("[MSGWATCH] ARMED on ND-100 phys 0x00420D00..0x00420F00 (both message blocks). "
                    + "The L1 watch is DISABLED for this run - one ring, one subject.");
            }
            else if (_nd500cpu != null)
            {
                _nd500cpu.ArmL1FaultWatch = true;
            }

            // ── ASK SINTRAN HOW BIG IT THINKS THE SEGMENT IS ──────────────────────────────
            // Every other question about the 13,359 faults has been answered by reading our own
            // side. This one asks the machine. LIST-SEGMENT-TABLE-ENTRY prints, per the command
            // reference, "the size of the segment ... and allocation in the swap file" for a
            // PHYSICAL segment number - and the census says every fault carries psn=12, with
            // psn=11 the program side of the same domain.
            //
            // WHY IT MATTERS: the mapping stops at exactly 1024 pages = 2 MB, against a DSEG of
            // 2,184,977 bytes. If SINTRAN's own table declares 1024 pages, then a fault past the
            // end is a LEGITIMATE refusal and everything observed follows - a correct report,
            // answered, with no mapping change, forever. If it declares 1067, that reading dies
            // and the refusal is somewhere else.
            //
            // Asked BEFORE the run: the declared size is set at placement, and after RUN the
            // process may be gone along with its table entry. Both segments, because a number
            // is much easier to believe when its sibling reads the way you would expect.
            // ASK FOR ALL SEGMENTS, NOT FOR A NUMBER. THE RADIX BIT ME ONCE ALREADY.
            //
            // MEASURED 2026-08-28: asking for "12" returned
            //     Phys. segment no.:.... 12B   (in use)
            //     Segment name: ........ (SYSTEM)TERMINAL-1
            //     Segment size in pages: 1B
            // SINTRAN read the parameter as OCTAL - 12B is decimal 10 - so that is a completely
            // different segment, and it answers in full: in use, named, with a size. Nothing in
            // the reply says "you asked the wrong question". Our census psn is DECIMAL (it comes
            // from cpu.MmuFaultPsn), so decimal 12 would have to be typed as 14 here.
            //
            // Rather than convert and hope, ask for ALL: the reference says "<segment number>
            // equal to ALL or -1 indicates all segments". Then the segment is identified by its
            // NAME, which carries no radix at all, and the whole table is on record for the next
            // question instead of just one row.
            {
                int atSeg = ConsoleLength();
                Flush("=====[ N500: list-segment-table-entry ALL ]===== (ALL, because the "
                    + "parameter is read as OCTAL and a wrong-radix answer looks perfectly valid)");
                Type("list-segment-table-entry");
                RunUntilAny(atSeg, 60_000, "segment", "SEGMENT", "number", "NUMBER", "N500:");
                Step("ALL", 180_000, "N500:");
            }

            int atRun = ConsoleLength();
            if (!string.IsNullOrEmpty(_logWatchDeferred))
            {
                string[] lwParts = _logWatchDeferred.Split(':');
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr = Convert.ToUInt32(lwParts[0], 8);
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchPil =
                    lwParts.Length > 1 && lwParts[1].Length > 0 ? Convert.ToInt32(lwParts[1], 10) : -1;
                if (lwParts.Length > 2 && lwParts[2].Length > 0)
                    RetroCore.CPU.ND100.CpuND100.DiagLogWatchMax = Convert.ToInt32(lwParts[2], 10);
                // ND100_LOGWATCH2=<octal>: a second cell, same log, same pil/max.
                string lw2 = Environment.GetEnvironmentVariable("ND100_LOGWATCH2");
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr2 =
                    string.IsNullOrEmpty(lw2) ? 0xFFFFFFFF : Convert.ToUInt32(lw2.Split(':')[0], 8);
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchLog.Clear();
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchHits = 0;
                Flush($"[LOGWATCH] armed at RUN: {_logWatchDeferred} (second cell: {lw2 ?? "none"})");
            }
            // ND100_TRACE_AT_RUN=<loHex>:<hiHex> arms a PC-gated ND-100 instruction trace at RUN
            // (file D:\sintran-nd100-trace-<tag>-run.txt). Built to read the LIVE ND-500 monitor
            // program (Version J04) around its MON 317B at 0xAC0D - the carved L07 S3SM5 image is a
            // different version and decodes as data there. [2026-09-09]
            {
                string tr = Environment.GetEnvironmentVariable("ND100_TRACE_AT_RUN");
                if (!string.IsNullOrEmpty(tr) && tr.Contains(':'))
                {
                    string[] tp = tr.Split(':');
                    ArmNd100Trace($"{tag}-run", Convert.ToUInt32(tp[0], 16), Convert.ToUInt32(tp[1], 16));
                }
                // ND100_TRACE_AT_MON=<octal>: the one-call window (see TraceAtMonCheck). Set here, at
                // RUN, so the PLACE-DOMAIN phase's own calls of that number do not open it.
                string tm = Environment.GetEnvironmentVariable("ND100_TRACE_AT_MON");
                if (!string.IsNullOrEmpty(tm))
                {
                    string[] parts = tm.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
                    _traceAtMonSeq = new int[parts.Length];
                    for (int i = 0; i < parts.Length; i++) _traceAtMonSeq[i] = Convert.ToInt32(parts[i], 8);
                    _traceAtMonSeqIdx = 0;
                    _traceAtMon = _traceAtMonSeq[_traceAtMonSeq.Length - 1];
                    _traceAtMonOpen = false;
                    _traceAtMonLogSeen = _bridge?.MonCallLogTotal ?? 0;
                    Flush($"[TRACE-AT-MON] waiting for the first forwarded MON {tm}B after RUN");
                }
            }
            Flush($"=====[ N500: run ({domain}) ]===== (instrumented; wait: {expectMarker} | N500:)");
            Type("run");
            // DETERMINISTIC TYPE-AHEAD (2026-09-11): opt-in. Type() writes into the ND-100 serial
            // input buffer (the terminal), which is where an interactive ND-500 program reads its
            // params via INBT. The parked-on-input prod loop below only delivers `inputs` while the
            // RUN marker has NOT been seen - a ~40% race (banner-vs-command) that leaves the program
            // reading a stray later line as its answer. Queuing the input lines HERE, right after
            // "run", puts them in the buffer BEFORE the program reads, so it drains them in order
            // regardless of banner/park timing - no race. Used by CONVERT-DOM. The prod loop still
            // runs harmlessly (nothing left parked once the queued input is consumed).
            if (typeAheadInputsAfterRun && inputs != null)
            {
                foreach (string line in inputs)
                {
                    Flush($"[{tag}] type-ahead after run (queued into terminal): '{line}'");
                    Type(line);
                }
            }
            // 300s, not 180s. MEASURED runs 7-8: RUN produced NO output inside 180s and ended with
            // the swapper parked in WAIT at PC=0x08008255 on an unanswered MON 377B (forwarded=10,
            // 3MONCO=9 - exactly one call outstanding, in both runs). "No answer yet" and "hung"
            // are DIFFERENT CLAIMS and this fixture cannot tell them apart at 180s. Give SINTRAN
            // room before calling it a stall; if the counts are still 10/9 at 300s the call is
            // genuinely unanswered rather than slow, and that is a result either way.
            // 600s. MEASURED run 18: no crash any more, but RUN hit the 300s window with the domain
            // still making progress - 56 page faults over 8 distinct PCs, 208 MON round-trips, and
            // the LAST faults were in logical segments 4 and 5 (addr 0x20000000/0x28000000), which
            // no earlier run ever reached. Every fault is a full round-trip through real SINTRAN,
            // so the rate is ~0.7/s and 300s simply may not be enough to finish the runtime init.
            // "Still going when the window closed" and "stuck" are different claims; doubling the
            // window separates them - it either completes or it plateaus with repeats.
            // ── WAIT, THEN PROD - BUT ONLY WHEN THE PROGRAM IS ACTUALLY WAITING FOR US ────
            //
            // MEASURED 2026-08-27, and it invalidated three verdicts before it was understood.
            // CODE-COVERAGE and CONVERT-DOM-A03 both scored -1 "timeout" here, and BOTH were
            // running perfectly: each had made its MON round trips, then parked stopMode=WAIT on
            // MON 1B (InByte) at its own interactive prompt. Their banners appeared the instant
            // the harness later typed `exit` and satisfied that read - CODE-COVERAGE's output
            // then matched nd500x byte for byte, welcome text, "Program language:" prompt and all.
            //
            // So the old shape was a DEADLOCK BETWEEN INSTRUMENT AND SUBJECT: the test waits for
            // output that the program will not release until someone types, and the test types
            // nothing. Scored as a defect in the program. Most of this corpus is interactive
            // ("Auto:", "Program language:", "FCOM:", "NDL:", "Give real as ASCII string:"), so
            // this ordering had to be fixed before ANY -1 from this call could be believed.
            //
            // WHY THE PROD IS CONDITIONAL. Blindly sending a CR after a timeout would inject a
            // keystroke into whatever prompt a legitimately BUSY program reaches later - the same
            // class of mistake as the NLL installer driver that answered "3" into a user-name
            // question. So we prod ONLY when the CPU is parked AND its last monitor call was a
            // read. That distinguishes "waiting for me" from "still working" using the machine's
            // own state instead of a wall clock.
            //
            // WHAT WE SEND IS PART OF THE MEASUREMENT. An empty line is not a neutral nudge - it
            // is an ANSWER, and LED answered it with "THIS TERMINAL TYPE IS UNKNOWN" three times
            // in a row before this list existed. So the prod sends the program's own expected
            // reply when one is known, and falls back to a bare CR when it is not. The log names
            // which of the two it did, so a later reader can tell a program that needed no help
            // from one that was hand-fed.
            // RUN wait is env-overridable (RETROCORE_ND500_RUN_WAIT_MS): a REAL conversion (e.g.
            // CONVERT-DOM writing a whole :DOM) needs ~13 min AFTER the demand-zero fallback unblocks
            // the output write, far past the 240s default - so a long convert would be cut off mid-
            // write. Default stays 240s so the other domain tests are unaffected; set the env for the
            // long converters. [2026-09-11]
            int runWaitMs = int.TryParse(Environment.GetEnvironmentVariable("RETROCORE_ND500_RUN_WAIT_MS"), out int rw) && rw > 0 ? rw : 240_000;
            int runIdx = RunUntilAnyInstrumented(atRun, runWaitMs, expectMarker, "N500:");
            for (int prod = 0; runIdx < 0 && prod < 3 && IsParkedOnInput(); prod++)
            {
                string reply = inputs != null && prod < inputs.Length ? inputs[prod] : string.Empty;
                Flush($"[{tag}] parked on a terminal read (MON 1B) - prod #{prod + 1} sending " +
                      (reply.Length > 0 ? $"'{reply}'" : "a bare CR") +
                      "; this is the program waiting for US, not a stall");
                Type(reply);
                runIdx = RunUntilAnyInstrumented(ConsoleLength(), 120_000, expectMarker, "N500:");
            }
            // -- POST-MARKER SESSION (opt-in; #49) -------------------------------------------
            // WHY THIS PHASE HAS TO EXIST AT ALL. The prod loop above runs only WHILE the marker
            // has NOT been seen (`runIdx < 0`). For an interactive program the marker IS its
            // banner, so the loop exits the instant the program identifies itself - and everything
            // after the banner, which is the entire session, was unreachable. That is why the
            // LINKAGE-LOADER could be driven to `Nll:` and no further: not a missing input string,
            // a phase that did not exist. [measured 2026-08-28]
            //
            // OPT-IN ON PURPOSE. Fifteen domain tests share this runner. With `sessionInputs` null
            // the behaviour is byte-for-byte what it was, so adding a session to ONE domain cannot
            // change the other fourteen.
            //
            // WE WAIT FOR THE PARK, NOT FOR A DELAY. Each line is sent only once the CPU is
            // WAIT-parked on a MON 1B read, i.e. the program is waiting for US. Typing on a timer
            // instead injects a keystroke into whatever prompt happens to arrive later - the exact
            // mistake the prod loop's own comment records the installer driver making when it
            // answered "3" into a user-name question.
            if (sessionInputs != null && sessionInputs.Length > 0 && runIdx == 0)
            {
                Flush($"[{tag}] marker seen - starting a {sessionInputs.Length}-line session");
                if (sessionPacedOnPromptText && !string.IsNullOrEmpty(sessionPrompt))
                {
                    // PACED ON THE PROMPT TEXT (opt-in, 2026-09-18, LINKER-B01). For a program that
                    // neither WAIT-parks on its read (so the park-paced default never fires - measured:
                    // "session stopped before line 1") nor tolerates type-ahead (LINKER's line editor
                    // lost everything after ~75 queued characters and waited 45 minutes for the rest
                    // of a half-received line). Send ONE line each time a NEW prompt appears.
                    //
                    // WHERE THE SEARCH STARTS is the whole trick (memory search-window-starting-at-now):
                    // line 1 searches from 0, because this prompt text cannot appear before the program
                    // starts and it may already be on screen by now; every later line searches from the
                    // console length taken just BEFORE the previous line was typed, so the previous
                    // prompt cannot satisfy it but the next one - printed after that line - does.
                    int searchFrom = 0;
                    bool backAtMonitor = false;
                    for (int i = 0; i < sessionInputs.Length; i++)
                    {
                        int got = RunUntilAnyInstrumented(searchFrom, 1_200_000, sessionPrompt!, "N500:");
                        if (got != 0)
                        {
                            Flush($"[{tag}] session stopped before line {i + 1} ('{sessionInputs[i]}') - "
                                  + (got == 1 ? "the program returned to N500:" : $"no new '{sessionPrompt}' within 1200s"));
                            backAtMonitor = got == 1;
                            break;
                        }
                        searchFrom = ConsoleLength();
                        Flush($"[{tag}] prompt-paced line {i + 1}/{sessionInputs.Length}: '{sessionInputs[i]}'");
                        Type(sessionInputs[i]);
                    }
                    // Only wait for N500: when the program has NOT already returned there. MEASURED
                    // 2026-09-22 (LINKER-B01, stamped transcript): the session stopped at 129 s because
                    // the program was back at N500:, and this wait then searched for a SECOND N500:
                    // from the end of the console for its full 600 s. Ten of the run's twelve minutes.
                    if (!backAtMonitor)
                    {
                        int end = RunUntilAnyInstrumented(ConsoleLength(), 600_000, "N500:");
                        Flush($"[{tag}] after the last line: N500: {(end == 0 ? "reached" : "NOT reached within 600s")}");
                    }
                }
                else if (sessionWaitForPromptText)
                {
                    // TYPE-AHEAD, QUEUE EVERYTHING UP FRONT (the nd500x model).
                    // MEASURED 2026-09-08 (run 4, pure console): NC-A06 prints its banner and then
                    // BLOCKS on its command read WITHOUT printing a reliable prompt first - "NC:"
                    // appears only AFTER a command is consumed ("no such command" precedes the first
                    // "NC:"). While it is blocked the ND-100 servicer spins polling the empty input
                    // buffer (PC 11302B-11306B). So there is no prompt to wait for and no WAIT-park
                    // to detect: waiting deadlocks. Type() writes straight into the ND-100 serial
                    // input buffer, so we QUEUE every line now and let NC drain them in order as it
                    // reads (COMPILE A,A,A, then EXIT). This is exactly how nd500x pre-queues console
                    // input for the same compiler. Opt-in, so the loader's park path is unchanged.
                    for (int i = 0; i < sessionInputs.Length; i++)
                    {
                        Flush($"[{tag}] type-ahead line {i + 1}/{sessionInputs.Length}: '{sessionInputs[i]}'");
                        Type(sessionInputs[i]);
                    }
                    // Now let NC read the queue, COMPILE, and EXIT back to N500:. 1200s: each MON
                    // round-trip on this lane is ~150ms and the compile makes many, so give it room.
                    Flush($"[{tag}] queued {sessionInputs.Length} line(s); waiting for NC to compile and reach N500: ...");
                    int done = RunUntilAnyInstrumented(ConsoleLength(), 1_200_000, "N500:");
                    Flush($"[{tag}] post-compile wait index = {done} (0=N500: reached / NC exited, -1=timeout)");
                }
                else
                {
                    for (int i = 0; i < sessionInputs.Length; i++)
                    {
                        // DEFAULT - wait for the WAIT-park on a MON 1B read (IsParkedOnInput). The
                        // linkage loader blocks on its read, so this is exact for it. 300s, not 60s:
                        // a slow program can take minutes of page-fault-heavy init before the read.
                        if (!RunUntilParkedOnInput(300_000))
                        {
                            Flush($"[{tag}] session stopped before line {i + 1} ('{sessionInputs[i]}') - "
                                  + "the CPU is not parked on a terminal read, so it is not waiting for us");
                            break;
                        }
                        Flush($"[{tag}] session line {i + 1}/{sessionInputs.Length}: '{sessionInputs[i]}'");
                        Type(sessionInputs[i]);
                        // Wait for the program's own prompt when we know it, so each line is only sent
                        // after the previous one has been consumed and answered.
                        if (!string.IsNullOrEmpty(sessionPrompt))
                            RunUntilAnyInstrumented(ConsoleLength(), 300_000, sessionPrompt!, "N500:");
                        else if (i == sessionInputs.Length - 1)
                        {
                            // THE LAST LINE MUST BE CONSUMED BEFORE THE RUN IS JUDGED. MEASURED
                            // 2026-09-26 (AUTOMAKE): EXIT was typed while the program sat parked on its
                            // MON 1B read, RunUntilParkedOnInput returned at once - the CPU was STILL
                            // parked on that same read, the keystrokes not yet delivered - and the run
                            // ended 0.1 s later with the program exactly where it was. With no prompt
                            // text to wait for, the only completion signal a last line has is the
                            // monitor prompt coming back.
                            int back = RunUntilAnyInstrumented(ConsoleLength(), 300_000, "N500:");
                            Flush($"[{tag}] after the last line: N500: {(back == 0 ? "reached" : "NOT reached within 300s")}");
                        }
                        else
                            RunUntilParkedOnInput(60_000);
                    }
                }
            }

            // -- POST-MARKER RAW-KEY SESSION (opt-in; T1.5 LED edit-and-save) -----------------
            // WHY A DELEGATE AND NOT MORE sessionInputs. sessionInputs sends each line through
            // Type(line), which ALWAYS appends a CR. A full-screen editor like LED is driven by
            // TDV function keys - the HOME key ↖ = GS (0x1D), no CR - to cross from the home
            // command line into the work area. A CR after the GS would be typed as text once the
            // cursor is in the buffer. So a program that needs bare control bytes interleaved with
            // CR-terminated lines cannot be expressed as sessionInputs at all. sessionAction hands
            // the fixture the raw floor: it closes over `this` and can call Type(text, enter:...),
            // _machine.SerialDataOutput((char)0x1D), RunUntilParkedOnInput(...) and Flush(...) in
            // whatever order the editor needs. Opt-in: the 15 fixtures that pass no sessionAction
            // run byte-for-byte as before. Only fired when the marker was actually reached.
            if (sessionAction != null && runIdx == 0)
            {
                Flush($"[{tag}] marker seen - running a raw-key session (sessionAction)");
                sessionAction();
            }

            string runTail = ConsoleText();
            string produced = runTail.Length > atRun ? runTail.Substring(atRun) : string.Empty;
            Flush(produced.Length > 0 ? produced.TrimEnd() : "(no output)");
            Flush(Nd500StateLine("after RUN"));
            // The cross-thread inspection race (CpuND500._suppressMmuFaults, 2026-09-19): how many
            // real ND-500 faults arrived while the other thread had an inspection in flight. Each
            // of these used to be swallowed and re-raised with mms=0 psn=0 = "Illegal physical segment".
            Flush($"[after RUN] FaultsDuringForeignInspection={_nd500cpu?.FaultsDuringForeignInspection.ToString() ?? "(no macro CPU)"}");
            // Fifteen domain fixtures share this runner, so ONE call here gives every one of them
            // the monitor-answer delivery numbers - see ReportServicer for why they matter and for
            // why this lane had none of them until 2026-09-01.
            ReportServicer($"after RUN {tag}");
            // DID THE PROGRAM ACTUALLY RUN? The marker verdict is a STRING match and cannot say.
            // The rule (project CLAUDE.md, 2026-09-04): a program ran only when it reached MON 0B
            // ExitFromProgram and is not still parked. The octobus lane has printed these three
            // signals since B13; this lane printed none of them, so "CAT-500 reached its prompt" and
            // "CAT-500 finished" read the same in a transcript (plan item 3, 2026-09-26). Same
            // counters as DumpProgramCompletionVerdict on the octobus lane: MonCallsByNumber[0] and
            // MonitorCallRestartsTaken accumulate; stop mode is a sample.
            if (_microwordAdapter != null)
            {
                // MICROWORD LANE: the 3022 servicer's counters are not fed here (messages=0 every
                // run), so reading them said "NEVER EXITED" for a CONVERT-DOM whose own stop log
                // carried `X5CPU=1 MON 0B argc=0 P=0x08025DB7` (measured 2026-09-26). The adapter's
                // stop log is this lane's record of every MON stop; count the exits there.
                int uwExits = 0;
                var log = _microwordAdapter.StopLog;
                if (log != null)
                    for (int li = 0; li < log.Count; li++)
                        if (log[li].Contains(" MON 0B ")) uwExits++;
                Flush($"----- DID `{domain}` ACTUALLY RUN? ({tag}, microword lane) -----");
                Flush($"  MON 0B ExitFromProgram stops  : {uwExits}   (from the adapter's stop log{(log == null ? " - NOT ARMED, so this is unknown, not zero" : "")})   -> {(uwExits > 0 ? "reached its own exit" : (log == null ? "UNKNOWN" : "NEVER EXITED"))}");
                Flush($"  VERDICT: `{domain}` {(uwExits > 0 ? "RAN - reached MON 0B" : (log == null ? "UNMEASURED on this lane (stop log not armed)" : "DID NOT FINISH - no MON 0B in the stop log"))}");
            }
            else if (_nd500if?.Servicer != null)
            {
                var sv = _nd500if.Servicer;
                int exits;
                sv.MonCallsByNumber.TryGetValue(0, out exits);
                StopMode? stop = _nd500cpu != null ? _nd500cpu.StopMode : (StopMode?)null;
                Flush($"----- DID `{domain}` ACTUALLY RUN? ({tag}) -----");
                Flush($"  MON 0B ExitFromProgram posted : {exits}   -> {(exits > 0 ? "reached its own exit" : "NEVER EXITED")}");
                Flush($"  final stop mode               : {stop}   -> {(stop == StopMode.WAIT ? "STILL PARKED (a sample, not a terminal state)" : "not parked")}");
                Flush($"  domain ever ran               : {sv.MonitorCallRestartsTaken} monitor-call restarts taken");
                Flush($"  VERDICT: `{domain}` {(exits > 0 ? "RAN - reached MON 0B" : "DID NOT FINISH - no MON 0B; a marker match alone is not a run")}");
            }
            BusDelta("run");

            // ── PST DUMP - decode the bytes, do not reason about them ─────────────────────
            // MEASURED 2026-08-24, third run: RUN reached MICFU=0x13 (23B StartProcess) with
            // P=0x08000004 and then took TRAP 46B - "PST entry 11 is ZERO - no mapping exists
            // (segment 1, cap=0x000B, isInstruction=True)".
            //
            // Two explanations fit that message equally well and they need OPPOSITE fixes:
            //   (a) PSTP points somewhere that is not SINTRAN's physical segment table, so the walk
            //       reads zeros that are not the table's zeros;
            //   (b) PSTP is right and SINTRAN genuinely has not filled entry 11 at this moment.
            // A message cannot tell them apart. The raw table can, so dump it.
            //
            // NOTE THE STRIDE. InstallGuestSegmentTable sets Nd500HalfwordTables, so ReadPstEntry
            // reads a HALFWORD at PSTP + psn*2. Both readings are printed side by side, because
            // reading this table at the wrong stride produces plausible-looking entries - and there
            // is already a live stride disagreement in this code: SetPstEntry ALWAYS mirrors as a
            // 32-bit word at PSTP + psn*4 with no halfword branch, so anything it writes while
            // Nd500HalfwordTables is set is invisible to the reader. That path (growable segments,
            // KSTACK) is NOT the one that produced this trap - InstallSwapperMapping does not call
            // SetPstEntry - but it is a real defect and this dump will show it the day it bites.
            if (_nd500cpu != null)
            {
                // WHICH START PATH RAN? This decides whether CED could have been loaded AT ALL, and
                // the harness was not printing it - so the question "is CED wrong?" could not be
                // answered from any transcript produced so far. OnStartProcess has two branches:
                //   * context block  -> StartProcessFromContextBlock, which DOES load CED from
                //     ctx+0x5C (byte-masked) - matching the microcode's NEW_CED at 015053, measured
                //     independently in the microword trace (see the replay-spec doc);
                //   * 21B register image -> StartProcessFromRegisterImage, which has NO context
                //     block to read, so CED simply stays whatever it was (0).
                // If the trap's CED=0 came from the register-image branch then "CED is wrong" is not
                // a bug in the loader at all - it is a start path that never had the value.
                // Did SINTRAN write the physical segment table at any point during RUN? This is
                // the whole question: entries 11/12 are named by a valid capability and are zero.
                // An EMPTY dump here means no write reached the window - which, with the arming
                // line above confirming the watch was live, is evidence SINTRAN was never asked
                // (or never acted), NOT evidence that the trace missed it.
                // WHICH WINDOW IS THIS DUMP ABOUT? Both watches share one ring, so the
                // heading alone cannot say. Print each watch's own account of its coverage
                // first: if the L1 watch armed, it took the ring over (and cleared it), and
                // everything below is the L1 table page, not the PST.
                Flush($"[L1WATCH] {_nd500cpu.L1FaultWatchReport}");
                // WHO BUILT THE TABLE, AND HOW WIDE IS IT? The measured L1 entries are
                // HALFWORDS with bit 15 clear, and the only code in this tree that writes a
                // page-table entry that way is WritePte on the growable path - the 32-bit
                // loader path would have put 0x8000 in the first halfword. So this report
                // names our own machinery, and l1Entries is the number the whole question
                // turns on. Printed unconditionally: the equivalent Logger.Log lines are at
                // Debug/Warning and do not reach this transcript, which is why a run with 88
                // faults showed zero growable log strings and that proved nothing.
                Flush($"[GROWABLE] {_nd500cpu.GrowableSegmentsReport}");
                // THE PAGE-FAULT CENSUS. Printed unconditionally and for the same reason as the
                // GROWABLE report above: the per-fault detail lives in Logger lines this
                // transcript never receives. Ronny's call (2026-08-28) was to census before
                // touching the subtype mapping, because the last time a subtype was blamed here
                // the real discriminator was the fault count per instruction. Both numbers are
                // in this report.
                // MOVED OUT OF THIS GUARD 2026-09-21 - see the block just after the closing
                // brace of `if (_nd500cpu != null)`. Both reports read SERVICER state, which
                // exists on BOTH lanes, so sitting here made them invisible on the microword
                // lane. Same defect as RetroCore e4d986a9a (the ND-100 PC watch).

                // WHY THE CPU STOPPED - and specifically the DOUBLE FAULT, which is otherwise
                // INVISIBLE ON THIS LANE. RaiseTrap's double-fault arm (CpuND500.Trap.cs:449)
                // sets stopMode |= CRASHED and returns WITHOUT calling StopCpuWithReason, so the
                // usual "[ND-500] CPU STOPPED ... Reason:" console pair never appears; it records
                // LastDoubleFault and logs at Error level, which does not reach this transcript.
                // MEASURED 2026-08-28: the linkage loader ends stopMode=CRASHED with 32 fault
                // attempts against 31 posted records and NO stop reason anywhere in the capture -
                // the 32nd fault arrived while the 31st was still being dispatched, and the one
                // string that says so was written where nobody could read it. The octobus harness
                // has printed this all along; this one never did.
                // NOTE stopMode is a FLAGS field accumulated with |=, so CRASHED is STICKY - it
                // is not proof that the crash happened during THIS step. LastDoubleFault carries
                // the PC and the trap, which is what distinguishes a fresh crash from a stale bit.
                Flush($"[STOP] stopMode={_nd500cpu.StopMode} lastFaultingPC=0x{_nd500cpu.LastFaultingPC:X8}");
                // The retired-PC trail, frozen at the faulting instruction. Compare against
                // nd500-dis on the shipped PSEG: the first PC that is NOT a real instruction
                // boundary is where our decoder lost a byte.
                Flush("[ITRACE] " + _nd500cpu.DumpInstructionTrace());
                // Both INPUTS to every resume-PC decision, not just the answer - so "was trappingP
                // wrong, or was regs.PC not yet the next instruction" is answerable directly.
                Flush("[RESUME] " + _nd500cpu.DumpResumeDecisions());
                // ENTT/RETT balance and the base each RETT trusted - the two ways a return reaches
                // an address no ENTT ever wrote.
                Flush("[TRAPRET] " + _nd500cpu.DumpTrapReturns());
                // EVERY trap condition with its FIRST and LAST position on the shared event
                // clock. This report already existed and this harness never printed it - the
                // fourth instrument this session found writing where the lane does not read.
                // It is what makes traps orderable against the page-fault ring and the MON log.
                Flush("[TRAPSEQ] " + _nd500cpu.TrapConditionReport());

                // THE FIVE DIAGNOSTICS NO LANE HAS EVER PRINTED (wired 2026-08-29, enforced by
                // RetroCore.CPU.ND500.Tests DiagnosticsHaveCallersTests). Each existed, was correct,
                // and was silent. L1FaultWatchReport's own summary states the reason this matters:
                // "an unarmed or mis-aimed watch reports silence that reads exactly like nothing
                // was written" - which is the fake negative this session kept hitting.
                Flush("[ABORTGUARD] " + _nd500cpu.AbortGuardReport());
                Flush("[GROWABLE-SEGS] " + _nd500cpu.GrowableSegmentsReport);
                // Demand-trail dump (2026-09-10; its ASI demand-zero counter was removed 2026-09-18): the per-event
                // trail (seg / L2 / PFN each fill), surfaced by DumpDemandTrail. Only non-empty when
                // RETROCORE_ND500_DEMAND_TRAIL set the ring depth at CPU construction.
                Flush("[DEMAND-TRAIL] " + _nd500cpu.DumpDemandTrail());
                // PS_ASI PTE-table physical-write watch dump (see arming above). Each entry carries the
                // store's phys address + value + the C# writer stack, so a psn12 store that lands off
                // 0x007FB000+2N (or never fires) is visible against psn11's working 0x007FC800+2N.
                {
                    var _pwlog = RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchLog;
                    Flush($"[PHYSWATCH] @0x{RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddr:X8} span=0x{RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchSpan:X} hits={_pwlog.Count}"
                        + " extra=[" + string.Join(",", RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddrs.ConvertAll(a => "0x" + a.ToString("X8"))) + "]");
                    for (int _pi = 0; _pi < _pwlog.Count; _pi++) Flush("[PHYSWATCH#" + _pi + "] " + _pwlog[_pi]);
                }
                // END-OF-RUN raw read-back of the psn12 (0x7FB0xx) + psn11 (0x7FC8xx) PTE cells by the
                // SAME routing the MMU uses, plus the RAM identity. raw==written -> never cleared (fault
                // read 0 was a timing/order thing); raw==0 -> cleared after the populate.
                {
                    uint[] _probeAddrs = { 0x007FB002u, 0x007FB026u, 0x007FB02Eu, 0x007FB088u, 0x007FC800u, 0x007FC818u };
                    Flush($"[PTEPROBE] mpmHash={_nd500cpu.PteProbeMpmHash()} mpmStart=0x{_nd500cpu.PteProbeMpmStart():X8}");
                    for (int _qi = 0; _qi < _probeAddrs.Length; _qi++)
                    {
                        uint _a = _probeAddrs[_qi];
                        ushort _rd = _nd500cpu.PteProbeReadPhys16(_a);
                        bool _ok = _nd500cpu.PteProbeMpmRaw16(_a, out ushort _raw, out uint _mo);
                        Flush($"[PTEPROBE] phys 0x{_a:X8} readPhys16=0x{_rd:X4} rawMpm=" + (_ok ? $"0x{_raw:X4} (off 0x{_mo:X8})" : "(not MPM)"));
                    }
                    var _ram = (RetroCore.CPU.ND500.SharedMemory.WriteWatchRam)_nd500cpu.PteProbeMpmRam();
                    if (_ram != null)
                    {
                        Flush($"[RAMWATCH] offset=0x{_ram.WatchWriteOffset:X8} span=0x{_ram.WatchWriteSpan:X} hits={_ram.WatchWriteLog.Count} ramInstance={_ram.InstanceId}");
                        for (int _ri = 0; _ri < _ram.WatchWriteLog.Count; _ri++) Flush("[RAMWATCH#" + _ri + "] " + _ram.WatchWriteLog[_ri]);
                    }
                }
                // (The OFTWATCH dump used to sit here, inside `if (_nd500cpu != null)`, and so
                // never printed on the microword lane. Moved to the BOTH LANES block below,
                // 2026-09-21 - it is an ND-100 probe and has nothing to do with the functional
                // ND-500 being present.)
                Flush("[L1WATCH] " + _nd500cpu.L1FaultWatchReport);
                Flush("[ND100MAP] " + _nd500cpu.ND100MappingReport);
                Flush("[DMEMRD] " + _nd500if.Servicer.DmemrdReport());


                // A READ WHOSE TRANSLATION FAULTED RETURNS ZERO, AND THE CALLER CANNOT TELL.
                // CpuND500.Memory.cs counts this because it has bitten before: the branch means
                // the translation reported a fault but no trap was dispatched, so InstructionAborted
                // stays clear and the instruction treats the returned ZERO as a value it just read.
                // That is indistinguishable from 'the cell holds zero' at the instruction level.
                // MEASURED 2026-08-29: the loader divides by zero on a cell that NOTHING writes and
                // that the shipped PSEG holds 0xC201A0C3 in - so 'never loaded' and 'read silently
                // faulted' both fit, and this counter is the signal that separates them.
                // The counter existed and this harness had never printed it.
                Flush($"[SILENTZERO] uncaught protection faults={_nd500cpu.UncaughtProtectionFaults}"
                    + $" lastVirtual=0x{_nd500cpu.LastUncaughtProtectionVirtual:X8}"
                    + $" lastPC=0x{_nd500cpu.LastUncaughtProtectionPc:X8}");
                // EVERY uncaught fault, not just the last one. The counter above says HOW MANY and
                // the last-* pair names ONE of them, which cannot answer the question that matters:
                // was a PARTICULAR access - the divide at 0xB001C78D reading its divisor - among
                // them? A last-wins field answers a question about a population with a sample of
                // one, and it reads as authoritative because the address it prints really did fault.
                // Grep this table for the PC in question: present means that instruction consumed a
                // silent zero, absent means every fault it hit was properly dispatched.
                Flush("[SILENTZERO-RING] " + _nd500cpu.UncaughtProtectionFaultReport());

                // LBYT PC WATCH (ND100_WATCH_LBYT_PC=<octal>), see CpuND100.DiagWatchLbytPc.
                if (RetroCore.CPU.ND100.CpuND100.DiagWatchLbytPc >= 0)
                {
                    var lb = RetroCore.CPU.ND100.CpuND100.DiagLbytLog;
                    Flush($"[LBYTWATCH] pc={Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagWatchLbytPc, 8)}B rows={lb.Count} (cap {RetroCore.CPU.ND100.CpuND100.DiagLbytMax})");
                    for (int li = 0; li < lb.Count; li++) Flush("  " + lb[li]);
                }

                // EVERY ND-100 MONITOR CALL, when ND100_MON_TRACE_ALL=1. This exists because the
                // console message we are chasing is printed on the ND-100 side, not by the ND-500
                // program: all five of the loader's MON 1B writes carry only "EXIT", and the prompt
                // after the message is N500: rather than @, so nd-500-mon caught an error and
                // printed it itself via MON 65B. The [LINKAGELOADER] trail cannot show that - it
                // carries the ND-500 program's forwarded calls ONLY.
                //
                // TWO gates had to come off, not one: the DataCommunication filter in
                // TraceMonitorCall, AND Logger.SetLogLevel(LogLevel.Error) above, which discards
                // anything written at Device level. Hence a list printed here rather than a log.
                //
                // Reads A on ENTRY, so this names WHICH calls happen and never which one failed.
                // THE ND-100 MONITOR-CALL TRAIL MOVED OUT OF THIS GUARD 2026-09-25 - its banner is
                // deliberately not spelled here, because the guard test searches for that literal
                // text and a mention inside this brace looks exactly like the bug.
                // See DumpNd100MonitorCallTrail(),
                // called after the guard closes. It reads only the ND-100 SINTRAN layer, which
                // exists on BOTH lanes, and sitting here made it microword-blind: measured the same
                // day, the functional lane printed "4301 shown of 4301" and the microword lane
                // printed nothing at all. That is the FIFTH instrument found behind this brace.
                // WHAT MADE THIS ONE SURVIVE THE GUARD TEST: ND100_MON_TRACE_ALL was not in
                // InstrumentRegistry, and NoNd100DumpBehindTheFunctionalGuardTests only checks
                // REGISTERED instruments - so registry coverage is not paperwork, it is what that
                // test can see. The knob is registered now.

                // WHAT THE DIVISOR READ ACTUALLY RETURNED, windowed to that cell. Together with
                // [SILENTZERO] this separates the three candidates: a value of 0xC201A0C3 means
                // the memory is fine and the divide is elsewhere; a zero WITH an uncaught
                // protection fault means the read faulted silently; a zero WITHOUT one means the
                // segment genuinely never carried the shipped bytes.
                Flush("[READTRAIL] " + _nd500cpu.DumpReadTrail());


                // EVERY access covering the arg2 slot, with the PC that made it. Reads AND writes,
                // oldest first - the list keeps the FIRST 64 and counts the rest, so a non-zero
                // dropped count means this is the head of the story and not all of it.
                // CAUTION reading Pc: it is P at the moment of the access, which is already the
                // NEXT instruction (measured 2026-08-23). Cross-check every PC below against
                // [ITRACE] above before naming a storing instruction.
                Flush($"[ARG2WATCH] watching 0x{_nd500cpu.WatchRecordAddress:X8} hits={_nd500cpu.WatchHitCount} dropped={_nd500cpu.WatchHitsDropped}");
                // THE ANSWER, stated rather than left to be counted by eye: any access
                // recorded BEFORE the first ENTT built a frame means the address was already
                // live guest data, and our trapFrameBase (THA+256) collided with it.
                Flush($"[ARG2WATCH] ENTT's actual frame base: 0x{_nd500cpu.LastEnterFrameBase:X8} -> +24 = 0x{_nd500cpu.LastEnterFrameBase + 24u:X8}; if that differs from the watched address this run answers NOTHING");
                for (int wi = 0; wi < _nd500cpu.WatchHitCount; wi++)
                {
                    RetroCore.CPU.ND500.CpuND500.WatchHit wh = _nd500cpu.GetWatchHit(wi);
                    Flush($"[ARG2WATCH]   #{wi} @[{wh.EventSeq}] {(wh.IsWrite ? "WRITE" : "read ")} at 0x{wh.VirtualAddress:X8} ({wh.Span}B) value=0x{wh.Value:X} PC=0x{wh.Pc:X8} B=0x{wh.B:X8}");
                }

                // Asked for by the ND-5000/octobus session 2026-08-29: on that lane the swapper
                // only ever asks SWPFU=1 (LNEWSWAP) and never 4 (LALLOPAGE), so nothing is queued
                // to it. This lane DOES reach allocation, so its histogram is the comparison.
                // The instrument is in the SHARED servicer and was only ever printed there.
                Flush("[SWPFU] " + _nd500if.Servicer.SwpfuHistogram());
                // EVERY ND-100 -> ND-500 MESSAGE THAT WAS DROPPED (answered 5ERANSWER = received but
                // not processed). CLEAN on a healthy run; a "*** MESSAGES DROPPED" line names the B12/B24
                // class - a message whose effect is silently missing. Re-run every DOM program and read
                // this line to catch non-handled messages. [Ronny 2026-09-12]
                Flush("[MSGDELIVERY] " + _nd500if.Servicer.MessageDeliveryReport());
                Flush($"[STOP] lastStopReason={_nd500cpu.LastStopReason ?? "(none)"}");
                Flush($"[STOP] lastDoubleFault={_nd500cpu.LastDoubleFault ?? "(none)"}");
                // COVERAGE BEFORE CONTENT. The ring below is only interpretable if the window
                // is still aimed where it was armed - print that FIRST, so an empty dump can
                // never be read as "SINTRAN wrote nothing" without the reader also seeing
                // whether we were still watching the live table.
                ReportPstWatchCoverage("at run end");
                // (A second MPMWATCH "shared MPM ring" dump of _nd500if.MpmTrace stood here
                // and was REMOVED 2026-09-21. It was inside `if (_nd500cpu != null)`, so it
                // printed nothing on the microword lane, and on the functional lane it merely
                // duplicated the copy in the SERVICER-STATE BOTH LANES block below - which is
                // the one that actually serves both lanes. Nothing is lost by dropping it.)

                Flush($"[START] {_bridge?.LastStartSourceReport ?? "(microword lane: no functional bridge)"}");
                Flush($"[START] CED={_nd500cpu.Registers.CED} CAD={_nd500cpu.Registers.CAD} PS={_nd500cpu.Registers.PS}");

                // ARE THE DOMAIN LIMITS ACTUALLY LOADED? StartProcessFromContextBlock reads
                // TOS@0x4C, LL@0x50, HL@0x54, THA@0x58 - on the MANUAL's authority (ND-05.017.01
                // Appendix A.1 register displacements). But the MEASURED microcode context load
                // (see the replay-spec doc: 23 reads, in order) shows CNTXTLOAD reads 0x00-0x48,
                // 0x5C, 0x60, 0x6C and 0x70 - and NEVER touches 0x4C-0x58. Those four live in the
                // DIT for the running domain, not in the context block. So we may be loading four
                // registers out of slots nothing ever writes.
                //
                // WHY IT MATTERS HERE. Run 11 (after the boundary-fault fix) got past the page
                // faults and then took:
                //   TRAP 44B pc=0x08000010 addr=0x0000000C mms=0xA0000008 psn=0
                // MM_ZEROCAP (0x8) = "zero in the capability", on LOGICAL SEGMENT 0 - and segment 0
                // has no capability at all (measured: CED0 seg0 prog=0000 data=0000). An instruction
                // in segment 1 computed a data address of 0x0000000C, i.e. a base register that
                // should carry a segment-1 pointer was ~ZERO. TOS=0 plus a small displacement is
                // exactly that shape. This line tests the hypothesis instead of arguing it.
                //
                // NOTE the trap dump's "operand:" text is NOT usable for this - it carries the
                // LAST recorded operand, which for the 44B line describes the PREVIOUS fault at
                // 0x0800453A. Instrumentation limitation, stated so it is not misread again.
                // ── THE DOMAIN'S ENTRY CODE ───────────────────────────────────────────────
                // MEASURED run 13, with the trap records finally reporting the right trap:
                //   PROTECT-REC: capability is ZERO - segment 0 is not in domain 0
                //   operand: mode=LOCAL_SHORT reg=0 disp=12 B=0x00000000 -> ea=0x0000000C
                //   REGS B=0 R=0 L=0x0800000A TOS=0 I1=0x08000004
                // LOCAL_SHORT is B-relative, so EA = B + 12, and B is ZERO - the instruction is a
                // perfectly ordinary local-variable access made before any stack frame exists. The
                // swapper's own operand dump on the earlier fault shows real values (B=0x08024278,
                // R=0x08024300), so this is specific to the placed domain.
                //
                // B comes from context block +0x08 - and the MEASURED microcode context load agrees
                // (CNTXTLOAD0+5, 'D,DAC,REG04', B:00000000->C0DE0008), so both engines take B from
                // the same slot and SINTRAN put 0 there. That is normal for a domain that has not
                // run: the program's own entry sequence is what builds the frame. P walked
                // 0x04 -> 0x0A -> 0x10, so two instructions DID execute and neither set B.
                //
                // So: read the entry bytes. Whether the first instruction is an ENTER/INIT-class
                // frame setup that we mis-execute, or something else entirely, is a question about
                // BYTES - and this project's rule is to decode the actual bytes rather than search
                // for the instruction we expect to find. Guarded: translation can fault, and a
                // diagnostic must never be the thing that kills the run it is describing.
                try
                {
                    var code = new StringBuilder();
                    for (uint i = 0; i < 24; i += 4)
                        code.Append($"{_nd500cpu.ReadVirtualMemory32(0x08000004u + i):X8} ");
                    Flush($"[ENTRY] words at virtual 0x08000004 (segment 1, the domain entry): {code}");
                }
                catch (Exception ex)
                {
                    // Naming the exception is the measurement when the read cannot be made.
                    Flush($"[ENTRY] could NOT read the entry bytes: {ex.GetType().Name}: {ex.Message}");
                }

                // CORRECTED 2026-08-28. This line used to end
                //     "(all four from ctx 0x4C-0x58, which the microcode never reads)"
                // and it was printed on EVERY lane. It is FALSE on both, in different ways, and it
                // cost a whole task: read next to THA=0x00000000 it says "we load THA from a slot
                // nobody writes", which is a defect that does not exist here.
                //
                // CLASSIC (this lane): THA is register AL#7, and the context chain both saves and
                // restores it. 010411 saves AL#7 to the block, 010451 loads it back, both at slot
                // ctx+0x58, and the vector fetch at 011623 computes DP := AL#7 + trapnum*4. The
                // slot walk of 010363-010417 gives 0x4C=AM#7, 0x50=LL, 0x54=a hole (010410 stores
                // nothing; 010450 discards it and 010462 derives HL := LL), 0x58=AL#7 - our own
                // map, arrived at independently, and agreeing with the manual's displacements
                // 23B-26B. So on this lane a zero THA means the process genuinely had no trap
                // handler area, which is a real state with its own trap number (T_THM, 45B).
                //
                // ND-5000: the claim came from CNTXTLOAD's read set, and CNTXTLOAD really does skip
                // 0x4C-0x58 - but it is not the only reader. The trap path touches the context
                // block at 0x5C, 0x50, 0x60 and 0x58 in four consecutive words (0o14021-0o14024,
                // all AA=6, context-relative), and TRAP_GEN1 copies 0x54 and 0x60 into the stop
                // message as the two status words. "Not restored at context-load time" and "never
                // read" are different claims and only the first is true.
                // Verified from the raw store, not a listing: TrapEn1_HandlerTableBase_RawDecodeDump
                // in the ND5000 microcode tests asserts MARG=0x36/AA=2 at 0o14011 and the 0x50/0x58
                // context reads at 0o14022/0o14024.
                //
                // Full carve: ND5000UC/docs/CLASSIC-STORE-TRAP-ENABLE-CARVE-2026-08-28.md
                Flush($"[START] TOS=0x{_nd500cpu.Registers.TOS:X8} LL=0x{_nd500cpu.Registers.LL:X8} " +
                      $"HL=0x{_nd500cpu.Registers.HL:X8} THA=0x{_nd500cpu.Registers.THA:X8} " +
                      "(ctx 0x4C-0x58; on this CLASSIC lane the microcode DOES save and restore " +
                      "them - THA is AL#7 at 0x58, saved 010411 / loaded 010451 - so a zero THA " +
                      "here means the process had no trap handler area, not that we read the " +
                      "wrong slot)");
                Flush($"[PST] PSTP=0x{_nd500cpu.PSTP:X8} nd500Halfword={_nd500cpu.Nd500HalfwordTables}");
                Flush($"[PST] {_bridge?.LastGuestPstReport ?? "(microword lane: no functional bridge)"}");
                if (_nd500cpu.PSTP != 0)
                {
                    var hw = new StringBuilder();
                    var wd = new StringBuilder();
                    for (uint i = 0; i < 32; i++)
                    {
                        uint ha = _nd500cpu.PSTP + i * 2;
                        uint wa = _nd500cpu.PSTP + i * 4;
                        uint h = ((uint)_nd500if.ReadSharedMemoryByte(ha) << 8)
                               | _nd500if.ReadSharedMemoryByte(ha + 1);
                        uint w = ((uint)_nd500if.ReadSharedMemoryByte(wa) << 24)
                               | ((uint)_nd500if.ReadSharedMemoryByte(wa + 1) << 16)
                               | ((uint)_nd500if.ReadSharedMemoryByte(wa + 2) << 8)
                               | _nd500if.ReadSharedMemoryByte(wa + 3);
                        hw.Append($"[{i}]={h:X4} ");
                        wd.Append($"[{i}]={w:X8} ");
                    }
                    Flush($"[PST] halfword stride (what ReadPstEntry USES): {hw}");
                    Flush($"[PST] word stride     (what SetPstEntry WRITES): {wd}");

                    // ── THE CAPABILITY TABLE ──────────────────────────────────────────────
                    // MEASURED in the previous run: PSTP=0x00035000 is REAL and POPULATED
                    // ([1]=40DC [2]=40DD [3]=00DE [4]=40AD [6]=40B0 [10]=01AC), so "PSTP points
                    // at the wrong place" is REFUTED. Entry 11 is genuinely zero while the
                    // capability for segment 1 says PSN 11. Two populated SINTRAN structures
                    // disagree, so the next thing to decode is the capability table itself.
                    //
                    // The walk (TryReadGuestCapability, ND-05.009.4 section 4.3 Figure 16):
                    //   PST[PS] -> process segment; capability at CED*256 + (instr?0:64) + seg*2
                    // Reproduced here WITHOUT touching the CPU, so the dump cannot fault or
                    // perturb the run it is describing.
                    uint psEntry = ((uint)_nd500if.ReadSharedMemoryByte(_nd500cpu.PSTP + _nd500cpu.Registers.PS * 2) << 8)
                                 | _nd500if.ReadSharedMemoryByte(_nd500cpu.PSTP + _nd500cpu.Registers.PS * 2 + 1);
                    uint psMode = (psEntry >> 14) & 3u;
                    uint psPfn = psEntry & 0x3FFFu;
                    uint capBase = psPfn << 11;   // PGSHIFT = 11 (2 KB pages)
                    Flush($"[CAP] PS={_nd500cpu.Registers.PS} PST[PS]=0x{psEntry:X4} mode={psMode} pfn=0x{psPfn:X4}" +
                          $" -> process segment at phys 0x{capBase:X8}; CED={_nd500cpu.Registers.CED} CAD={_nd500cpu.Registers.CAD}");
                    if (psMode == 0 && capBase != 0)
                    {
                        // WHICH DOMAIN NAMES THE RESIDENT SEGMENTS? Measured in the previous run:
                        // domain 0's segment 1 resolves to PSN 11 (program) / 12 (data), and guest
                        // PST[11] and PST[12] are both ZERO - while PST[1]=0x40DC and PST[2]=0x40DD
                        // ARE populated PS_ASI entries pointing at PFN 0xDC/0xDD = phys 0x6E000 /
                        // 0x6E800, which this code's own carve identifies as the swapper's data and
                        // program page tables. So SINTRAN has the swapper resident at PSN 1 and 2,
                        // and the domain-0 capability table names 11 and 12.
                        //
                        // Two readings fit, and they need opposite fixes:
                        //   (a) CED IS WRONG. We never load CED from the context block, so it sits
                        //       at 0; if the swapper's real domain is another number we are reading
                        //       the wrong 256-byte domain information table. The RIGHT one would
                        //       name PSN 1 and 2.
                        //   (b) CED is right and these really are segments SINTRAN has not swapped
                        //       in, i.e. the page fault is a legitimate swap-in request.
                        // Dumping SEVERAL domains separates them: if any domain's segment 1 names
                        // PSN 1/2, reading (a) is confirmed and the fix is to load CED.
                        //
                        // Non-zero entries only - a full 4 x 32 x 2 grid of mostly zeros buries the
                        // answer. The count of entries examined is printed so a silent "found
                        // nothing" cannot be mistaken for "there is nothing there" (plan rule 4).
                        int examined = 0;
                        int found = 0;
                        var caps = new StringBuilder();
                        for (uint ced = 0; ced < 4; ced++)
                        {
                            uint dit = ced * 256u;
                            for (uint s = 0; s < 32; s++)
                            {
                                uint pa = capBase + dit + s * 2;          // program capability table @ +0
                                uint da = capBase + dit + 64u + s * 2;    // data capability table    @ +64
                                uint pv = ((uint)_nd500if.ReadSharedMemoryByte(pa) << 8) | _nd500if.ReadSharedMemoryByte(pa + 1);
                                uint dv = ((uint)_nd500if.ReadSharedMemoryByte(da) << 8) | _nd500if.ReadSharedMemoryByte(da + 1);
                                examined += 2;
                                if (pv != 0 || dv != 0)
                                {
                                    found++;
                                    caps.Append($"CED{ced}.seg{s}: prog={pv:X4}(psn {pv & 0x3FFF}) data={dv:X4}(psn {dv & 0x3FFF}) | ");
                                }
                            }
                        }
                        Flush($"[CAP] examined {examined} capability slots across CED 0-3, segments 0-31; {found} non-zero:");
                        Flush($"[CAP]   {(found > 0 ? caps.ToString() : "(none - measurement covered the slots but every one was zero)")}");

                        // ── WHICH PROCESS SEGMENT HOLDS SANE CAPABILITIES? ────────────────────
                        // MEASURED run 9: RUN came back in 2 seconds with SINTRAN printing
                        //     ND-500(0) error:      Illegal physical segment
                        // which is ND-05.017.01 Appendix A "Error Codes from Swapper", code 22B
                        // PAGE_FAULT - "Illegal physical segment number in a page fault". So the
                        // REAL SWAPPER, executing on this CPU, received our page-fault report and
                        // REJECTED the physical segment number in it. The PSN we sent was 11, taken
                        // from the capability table on PS=10's process segment.
                        //
                        // So the question is which process segment is the right one. A carve note in
                        // CpuND500.ProcessControl.cs says PST[3] and PST[10] hold capability-table
                        // pages 0x0DE and 0x16C - but we MEASURE PST[10]=0x01AC (page 0x1AC), not
                        // 0x16C. If the note is right, we are reading a different page than the one
                        // that belongs to this process, and its capabilities would be stale rather
                        // than wrong-looking - which is exactly how they read (seg1 -> 11/12, and
                        // nothing else populated at all).
                        //
                        // Rather than guess between two pages, walk EVERY populated PST entry and
                        // print what its segment-1 capability says. The right process segment is the
                        // one naming PSNs that exist in this very table.
                        var seg1 = new StringBuilder();
                        int probed = 0;
                        for (uint p = 0; p < 32; p++)
                        {
                            uint ha = _nd500cpu.PSTP + p * 2;
                            uint e = ((uint)_nd500if.ReadSharedMemoryByte(ha) << 8) | _nd500if.ReadSharedMemoryByte(ha + 1);
                            if (e == 0) continue;
                            uint mode = (e >> 14) & 3u;
                            if (mode != 0) { seg1.Append($"PST[{p}]=0x{e:X4} mode{mode}(indexed - not flat, skipped) | "); continue; }
                            uint b = (e & 0x3FFFu) << 11;
                            uint pv = ((uint)_nd500if.ReadSharedMemoryByte(b + 2) << 8) | _nd500if.ReadSharedMemoryByte(b + 3);
                            uint dv = ((uint)_nd500if.ReadSharedMemoryByte(b + 64 + 2) << 8) | _nd500if.ReadSharedMemoryByte(b + 64 + 3);
                            probed++;
                            seg1.Append($"PST[{p}]=0x{e:X4}->phys0x{b:X6}: seg1 prog={pv:X4}(psn {pv & 0x3FFF}) data={dv:X4}(psn {dv & 0x3FFF}) | ");
                        }
                        Flush($"[CAPSCAN] segment-1 capability on every populated PST entry ({probed} flat entries probed):");
                        Flush($"[CAPSCAN]   {(seg1.Length > 0 ? seg1.ToString() : "(no populated PST entries at all - void measurement)")}");
                    }
                    else
                    {
                        Flush($"[CAP] process segment is NOT direct-indexed (mode={psMode}) - the flat dump above " +
                              "does not apply; the walk goes through an index page. NOT decoded here rather than " +
                              "decoded wrongly.");
                    }
                }
            }

            // ---- ND-100-SIDE DUMPS: BOTH LANES ----
            // Moved out of `if (_nd500cpu != null)` 2026-09-21, the FOURTH instrument found
            // behind that guard (after the PC watch in e4d986a9a and PFCENSUS/PFRING in
            // 3d410d50b). This one reads CpuND100 statics, so it has nothing to do with the
            // FUNCTIONAL CPU that the guard tests - and on the microword lane an ARMED
            // ND100_LOGWATCH recorded its hits and then printed NOTHING, which reads exactly
            // like "that cell is never written". Found while hunting the writer of the segment
            // STATE, where a false negative would have been believed.
            // LOGICAL WRITE WATCH (ND100_LOGWATCH), see the arming at the top of this runner.
            if (RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr != 0xFFFFFFFF)
            {
                var lw = RetroCore.CPU.ND100.CpuND100.DiagLogWatchLog;
                // The FILTER and the CAP are both printed, because either one turns "rows=0"
                // into something that is NOT "the cell is never written". hits= is the true
                // denominator; rows= is only what survived the filter and the budget.
                int lwv = RetroCore.CPU.ND100.CpuND100.DiagLogWatchValue;
                string lwFilter = lwv == -1 ? "any" : lwv == -2 ? "non-zero only" : $"=={Convert.ToString(lwv, 8)}B only";
                Flush($"[LOGWATCH] addr={Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr, 8)}B pil={RetroCore.CPU.ND100.CpuND100.DiagLogWatchPil} hits={RetroCore.CPU.ND100.CpuND100.DiagLogWatchHits} rows={lw.Count} value-filter={lwFilter} cap={RetroCore.CPU.ND100.CpuND100.DiagLogWatchMax}"
                    + (lw.Count >= RetroCore.CPU.ND100.CpuND100.DiagLogWatchMax ? "  *** CAP REACHED - later writes were DROPPED, not absent ***" : ""));
                for (int li = 0; li < lw.Count; li++) Flush("  " + lw[li]);
            }

            // OFTWATCH dump (CONVERT-DOM STATE-store investigation, 2026-09-14): records the
            // GUEST ND-100 PC + PIL at every read/write of the watched ND-100 physical WORD
            // (see CpuND100.OftWatch.cs). Armed via RETROCORE_ND100_OFTWATCH_ADDR; inert and
            // one line ("not armed") otherwise. Used to find which ND-100 instruction stamps
            // the SWMSG STATE halfword (physical word 0x210727 = MPM byte 0x420E4E).
            //
            // MOVED HERE 2026-09-21 from inside `if (_nd500cpu != null)`, where it had been
            // microword-blind since it was written - which is bleak, because the question it
            // was built to answer (who stamps the SWMSG STATE) is a microword-lane question.
            // Found by NoNd100DumpBehindTheFunctionalGuardTests on that test's first run.
            {
                var _n100oft = _machine?.cpu as RetroCore.CPU.ND100.CpuND100;
                if (_n100oft != null) Flush("[OFTWATCH] " + _n100oft.Nd100OftWatchReport());
                else Flush("[OFTWATCH] ND-100 CPU unavailable - trail NOT collected");
            }

            // T4.4 STATE DUMP (ND500UC_STATEDUMP=<path>): the whole control store with LARG
            // decoded, every AM/AL register, the PST and the tables - written ONCE to its own
            // file, with no behaviour log. State that does not change during a run belongs in a
            // file you can grep, not in a boot you have to repeat: "what is in control-store
            // word 007771B?" was a 4-minute run until this existed.
            //
            // MICROWORD LANE ONLY, and that is honest rather than an oversight - DumpMachineState
            // lives on CpuND500UC, so there is nothing to dump on the functional lane. The
            // instrument registry carries the row.
            {
                string sd = Environment.GetEnvironmentVariable("ND500UC_STATEDUMP");
                if (!string.IsNullOrEmpty(sd) && _microwordAdapter?.Cpu != null)
                {
                    _microwordAdapter.Cpu.DumpMachineStateToFile(sd, "run-end");
                    Flush($"[STATEDUMP] wrote {sd}");
                }
                else if (!string.IsNullOrEmpty(sd))
                {
                    Flush("[STATEDUMP] ND500UC_STATEDUMP is SET but the microword CPU is not "
                        + "present - nothing was written (it is a CpuND500UC dump)");
                }
            }

            // VALUE FIND (ND100_VALFIND). Same both-lanes block as the watch above - this dump
            // must NOT sit behind `if (_nd500cpu != null)`, which is where four earlier
            // instruments were found silently recording and printing nothing.
            if (RetroCore.CPU.ND100.CpuND100.DiagValFindValue >= 0)
            {
                var vfl = RetroCore.CPU.ND100.CpuND100.DiagValFindLog;
                Flush($"[VALFIND] value=0o{Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagValFindValue, 8)}"
                    + $" hits={RetroCore.CPU.ND100.CpuND100.DiagValFindHits} rows={vfl.Count}"
                    + $" cap={RetroCore.CPU.ND100.CpuND100.DiagValFindMax}"
                    + (vfl.Count >= RetroCore.CPU.ND100.CpuND100.DiagValFindMax
                        ? "  *** CAP REACHED - later writes were DROPPED, not absent ***" : ""));
                for (int vi = 0; vi < vfl.Count; vi++) Flush("  " + vfl[vi]);
            }


            // ---- SERVICER-STATE DUMPS: BOTH LANES ----
            // These two were inside the `if (_nd500cpu != null)` block above until 2026-09-21,
            // which silently switched them off on the MICROWORD lane - _nd500cpu is the
            // FUNCTIONAL CPU and is null there. Both reports read _nd500if.Servicer, which
            // exists on both lanes, so there was never a reason for them to sit behind that
            // guard. The cost was a fake negative: a microword run printed no census at all,
            // which reads exactly like "no page faults were posted".
            // This is the SAME defect as RetroCore e4d986a9a, where the ND-100 PC-watch dump
            // sat behind the same guard and an armed watch reported silence. Memory:
            // `instruments-with-no-caller` - audit an instrument PER LANE, not once.
            // FOUND BY: T2.2a needed the read/write split of NC's repeating BMOVE fault on the
            // microword lane and the census was simply absent from the log.
            if (_nd500if?.Servicer != null)
            {
                // Ronny's call (2026-08-28) was to census before touching the subtype mapping,
                // because the last time a subtype was blamed here the real discriminator was the
                // fault count per instruction. Both numbers are in this report.
                Flush("[PFCENSUS] " + _nd500if.Servicer.PageFaultCensusReport());
                // The ORDERED tail, so the fault posted last before a console error can be named.
                // The census above cannot do it - it aggregates by subtype and psn.
                Flush("[PFRING] " + _nd500if.Servicer.PageFaultRingReport());

                // The MPM5 shared-RAM ring, when ND100_MPMWATCH armed it. Says who wrote each
                // cell of the ND-100/ND-500 message area, with the ND-100 PC.
                if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ND100_MPMWATCH"))
                    && _nd500if?.MpmTrace != null)
                {
                    Flush("[MPMWATCH] " + _nd500if.MpmTrace.Dump());
                }

                DumpNd100Code();

                DumpNd100MonitorCallTrail();

            // The entry watch's own report, for when it is armed WITHOUT a code grab.
                if (RetroCore.CPU.ND100.CpuND100.DiagEntryWatchHi != 0)
                {
                    long et = RetroCore.CPU.ND100.CpuND100.DiagEntryCount;
                    var eb2 = new System.Text.StringBuilder();
                    eb2.Append($"[ENTRYWATCH] {et} entries into the watched PC range.").Append('\n');
                    eb2.Append("  FIRST (a call lands at a routine's START; mid-routine is a resume):").Append('\n');
                    var f2 = RetroCore.CPU.ND100.CpuND100.DiagEntryFirst;
                    for (int k = 0; k < (int)Math.Min(et, f2.Length); k++)
                        eb2.Append(FormatEntry(f2[k]));
                    if (et > f2.Length)
                    {
                        // DiagEntries() is OLDEST FIRST, so the newest rows are at the END. Taking
                        // k < 8 from the front printed the OLDEST eight under a heading that says
                        // LAST, duplicating the FIRST block and silently dropping every row past
                        // it. MEASURED 2026-09-24: a watch reported 19 hits, rows 17-19 were never
                        // printed, and their absence was written up as "control never reaches this
                        // address in that frame" - a false negative produced entirely by this loop.
                        eb2.Append("  LAST (newest last):").Append('\n');
                        var l2 = RetroCore.CPU.ND100.CpuND100.DiagEntries();
                        int tail = l2.Length < 8 ? l2.Length : 8;
                        for (int k = l2.Length - tail; k < l2.Length; k++)
                            eb2.Append(FormatEntry(l2[k]));
                    }
                    // The PC traces, when ND100_ENTRYWATCH_TRACE asked for them. Printed as the
                    // live execution order, which is the thing a carved listing cannot give.
                    if (RetroCore.CPU.ND100.CpuND100.DiagEntryTraceLen > 0
                        && RetroCore.CPU.ND100.CpuND100.DiagEntryTrace != null)
                    {
                        for (int t = 0; t < RetroCore.CPU.ND100.CpuND100.DiagEntryTraceUsed; t++)
                        {
                            var tb = new System.Text.StringBuilder();
                            if (RetroCore.CPU.ND100.CpuND100.DiagEntryPreTrace != null)
                            {
                                int psteps = RetroCore.CPU.ND100.CpuND100.DiagEntryPreTraceSteps[t];
                                tb.Append($"[ENTRYPRE {t}] {psteps} PCs BEFORE the hit, oldest first:").Append('\n');
                                var pr = RetroCore.CPU.ND100.CpuND100.DiagEntryPreTrace[t];
                                for (int s = 0; s < psteps; s++)
                                {
                                    tb.Append("  0o").Append(Convert.ToString(pr[s], 8));
                                    if ((s % 8) == 7) tb.Append('\n');
                                }
                                tb.Append('\n');
                            }
                            int steps = RetroCore.CPU.ND100.CpuND100.DiagEntryTraceSteps[t];
                            tb.Append($"[ENTRYTRACE {t}] {steps} PCs after the hit, in order:").Append('\n');
                            var tr = RetroCore.CPU.ND100.CpuND100.DiagEntryTrace[t];
                            for (int s = 0; s < steps; s++)
                            {
                                tb.Append("  0o").Append(Convert.ToString(tr[s], 8));
                                if ((s % 8) == 7) tb.Append('\n');
                            }
                            Flush(tb.ToString());
                        }
                    }
                    Flush(eb2.ToString());
                }
            }

            // ── THE PATH REPORT - the actual deliverable of this test ──────────────────────
            // _bridge is null on the microword oracle lane (see the SWAPMAP note after PLACE-DOMAIN).
            // MON forwarding on that lane goes through the servicer, not this bridge, so its round-trip
            // count and MON-call log are simply absent here - report that, do not crash.
            int roundTrips = _bridge?.RealSintranMonRoundTrips ?? 0;
            int fakeAnswers = RetroCore.CPU.ND500.Sintran.EmulatedMonPathMarker.Count;
            if (_bridge != null)
            {
                Flush(_bridge.MonPathReport());
                var mc = _bridge.MonCallLog;
                Flush($"[{tag}] MON-call exchange ({mc.Count} entries):");
                for (int i = 0; i < mc.Count; i++)
                    Flush($"[{tag}]   {mc[i]}");
            }
            else
            {
                // The microword lane's own stop log (CpuND500UCAdapter.StopLog, armed at attach):
                // every monitor-call and trap stop the engine answered, in order - the counterpart
                // of the bridge log above, so the two lanes' call sequences compare line for line.
                var sl = _microwordAdapter?.StopLog;
                if (sl == null)
                {
                    Flush($"[{tag}] MON-call exchange: (microword lane: no functional bridge MON-call log)");
                }
                else
                {
                    Flush($"[{tag}] MICROWORD stop log ({sl.Count} entries):");
                    for (int i = 0; i < sl.Count; i++)
                        Flush($"[{tag}]   {sl[i]}");
                }

                // ── THE 46B TRAP RECORDS AS SINTRAN RECEIVES THEM (opt-in: ND500UC_TRAPREC).
                // The servicer's [PFCENSUS] CANNOT answer on this lane and says so: the
                // MICROCODE writes the record here (CS 011314-011316), so the servicer posts
                // none and the census honestly reports 0. This reads the message back instead.
                // Word 0o22's bit 9 is the WRITE flag the swapper tests before asking SINTRAN
                // to allocate, which is the discriminator for T1.8 and T2.2a.
                // DEDUPLICATED, because a run that refaults on one instruction posts thousands
                // of IDENTICAL records - the distinct set plus a count is the useful shape, and
                // an undeduplicated dump buries it (`run-the-full-census-not-head-of-a-summary`).
                var tr = _microwordAdapter?.TrapRecordLog;
                if (tr != null && tr.Count > 0)
                {
                    var tally = new Dictionary<string, int>();
                    for (int i = 0; i < tr.Count; i++)
                    {
                        // Key on the RECORD FIELDS, not on P - the same fault refaulting is the
                        // case we most need collapsed, and P is identical there anyway.
                        string k = tr[i];
                        tally[k] = tally.TryGetValue(k, out int n) ? n + 1 : 1;
                    }
                    Flush($"[{tag}] MICROWORD trap records ({tr.Count} total, {tally.Count} distinct):");

                    // ── THE WHOLE SET GOES TO A FILE WHEN ASKED (ND500UC_TRAPREC_FILE).
                    // MEASURED 2026-09-26: this header said "905 total, 899 distinct" while only 296
                    // of those rows ever reached the console - and NOT as a tail truncation, because
                    // the last fault was present. So a census taken from the console output
                    // disagreed with the count printed directly above it, and the visible subset
                    // looked entirely plausible. That is the same reason StartLoadLog is file-backed:
                    // NUnit buffers test output and something between here and the terminal drops it.
                    // The list itself is complete, so writing it out costs nothing and makes the
                    // evidence match the count.
                    string trFile = Environment.GetEnvironmentVariable("ND500UC_TRAPREC_FILE");
                    if (!string.IsNullOrEmpty(trFile))
                    {
                        try
                        {
                            var lines = new List<string>();
                            lines.Add($"# {tr.Count} total, {tally.Count} distinct");
                            // Every RAW record in order, not the tally - order is what shows whether
                            // an address marches or repeats, and the tally destroys it.
                            for (int i = 0; i < tr.Count; i++)
                                lines.Add(tr[i]);
                            System.IO.File.WriteAllLines(trFile, lines);
                            Flush($"[{tag}] trap records written to {trFile} ({tr.Count} rows)");
                        }
                        catch (Exception ex)
                        {
                            // Say so rather than leaving a stale or absent file to be read as data.
                            Flush($"[{tag}] could not write {trFile}: {ex.Message}");
                        }
                    }

                    foreach (var kv in tally)
                        Flush($"[{tag}]   x{kv.Value,-6} {kv.Key}");
                }

                // ── THE PAGE TABLES AT EVERY RESTART (opt-in: ND500UC_PT_DUMP). Plan item X5.
                // Deduplicated the same way and for the same reason as the trap records above - a
                // run that refaults on one instruction restarts hundreds of times with an identical
                // walk - but kept in FIRST-SEEN ORDER rather than dictionary order, because the
                // question here is whether the walk's answer ever CHANGES during the run. A tally
                // alone would show two distinct lines and not which came first.
                var pt = _microwordAdapter?.PageTableLog;
                if (pt != null && pt.Count > 0)
                {
                    var ptOrder = new List<string>();
                    var ptCount = new Dictionary<string, int>();
                    for (int i = 0; i < pt.Count; i++)
                    {
                        string k = pt[i];
                        if (ptCount.TryGetValue(k, out int n))
                        {
                            ptCount[k] = n + 1;
                        }
                        else
                        {
                            ptCount[k] = 1;
                            ptOrder.Add(k);
                        }
                    }
                    Flush($"[{tag}] MICROWORD page-table walks ({pt.Count} total, {ptOrder.Count} distinct, first-seen order):");
                    for (int i = 0; i < ptOrder.Count; i++)
                        Flush($"[{tag}]   x{ptCount[ptOrder[i]],-6} {ptOrder[i]}");
                }

                // ── THE MICROWORD PHYSICAL-WRITE WATCH (ND500UC_PHYSWATCH).
                // ADDED 2026-09-26 BECAUSE THE INSTRUMENT HAD NO PRINTER ON THIS FIXTURE. The knob is
                // read by the CPU itself, so arming it here worked and its rows were then thrown away -
                // silence that reads as "nothing wrote the watched cell". The only existing printer is
                // in RetroCore.CPU.ND500.Tests's own boot fixture, which is a different test.
                // IN ORDER, not deduped: the point of a write watch is the SEQUENCE of values, and for
                // the chain walk at 0x080251BA the sequence IS the answer. PhysWatchHits is printed
                // beside the row count because the row list is capped and the hit counter is not - so a
                // truncated list says so instead of looking complete.
                // ── THE MACRO-INSTRUCTION TRACE (ND500UC_ITRACE_WINDOW), the microword counterpart
                // of ND500_ITRACE_WINDOW. Rows are printed IN ORDER and undeduped, because this
                // exists to be diffed line for line against the functional lane's trace. The total
                // is printed beside the row count so a WRAPPED ring announces itself instead of
                // looking like a complete trace - the functional side has burned runs on exactly
                // that, and a ring that silently drops its oldest rows reads as "the code never ran
                // earlier".
                var itr = _microwordAdapter?.Cpu?.ITrace;
                if (itr != null && itr.Count > 0)
                {
                    long total = _microwordAdapter.Cpu.ITraceCount;
                    string wrapped = total > itr.Count
                        ? $" - RING WRAPPED, the first {total - itr.Count} row(s) are GONE"
                        : "";
                    Flush($"[{tag}] MICROWORD instruction trace: {itr.Count} row(s) of {total} recorded{wrapped}:");
                    for (int i = 0; i < itr.Count; i++)
                        Flush($"[{tag}]   #{i,-5} {itr[i]}");
                }

                var pwuc = _microwordAdapter?.Cpu?.PhysWatchLog;
                if (pwuc != null && pwuc.Count > 0)
                {
                    Flush($"[{tag}] MICROWORD phys-write watch: {pwuc.Count} row(s) of "
                        + $"{_microwordAdapter.Cpu.PhysWatchHits} hit(s) (in order):");
                    for (int i = 0; i < pwuc.Count; i++)
                        Flush($"[{tag}]   {pwuc[i]}");
                }
            }

            // ── WHICH MESSAGE DID EACH STOP GET ANSWERED ON? ──────────────────────────────
            // The MON-call dump above shows the CONSEQUENCE (a 377B answered on the wrong
            // process's message gets 1013B); these two dumps show the CAUSE. Without them the
            // 2026-08-25 analysis had to be read off the code paths rather than measured, which
            // is exactly the gap that let a wrong conclusion stand twice in one session.
            //
            //   * PROCESS-MESSAGE MAP - is _processMessageByX5Cpu populated for BOTH processes?
            //     It is written only at "start-taken", so if either entry is missing, answering
            //     "on the running process's own message" has nothing to resolve to and would
            //     silently change nothing. An EMPTY map and a fix that does not work look
            //     identical from the outside.
            //   * MESSAGE LOG - carries the "ACTIVE-MSG old -> new (source)" trail, i.e. who moved
            //     the single pointer and when. That sequence is the mechanism itself.
            Flush($"[{tag}] {_nd500if.Servicer.ProcessMessageMapReport()}");
            var ml = _nd500if.Servicer.MessageLog;
            Flush($"[{tag}] servicer message log ({ml.Count} entries):");
            for (int i = 0; i < ml.Count; i++)
                Flush($"[{tag}]   {ml[i]}");

            Flush($"[{tag}] RUN marker index = {runIdx} (0='{expectMarker}', 1=N500:, -1=timeout)");

            // ── THE SEGMENT TABLE AFTER THE SESSION (2026-09-02) ─────────────────────────
            // The dump before RUN cannot show a segment the program CREATES while it runs:
            // the linkage loader's EXIT faulted 11 times on physical segment 14, which appears
            // in the MON trail for the first time at that fault and is in no dump before it.
            // Asked here, after the program has returned to N500: and before EXIT tears the
            // process down, so psn 14 has a NAME (its file) in the transcript. ALL, for the
            // same octal-radix reason as the dump before RUN.
            {
                int atSegAfter = ConsoleLength();
                Flush("=====[ N500: list-segment-table-entry ALL (AFTER the session) ]=====");
                Type("list-segment-table-entry");
                RunUntilAny(atSegAfter, 60_000, "segment", "SEGMENT", "number", "NUMBER", "N500:");
                Step("ALL", 180_000, "N500:");
            }

            // ── POST-RUN IN-MEMORY DISK DUMP (CONVDOM_DUMP_DISK=<path>) ───────────────────
            // WHY THIS EXISTS. The pack is mounted NON-DESTRUCTIVELY: AttachDeviceFile hands the
            // bytes to StorageManager.MountFromData(copyToMemory), so every write SINTRAN makes
            // during the run lands in the in-memory storage handle and NEVER in the .IMG on disk.
            // Inspecting the on-disk .IMG after a convert therefore measures the WRONG surface -
            // it shows the file empty even if the convert wrote a full :DOM into the live disk.
            // This dumps the LIVE in-memory pack (the same buffer SINTRAN's own reads/writes go
            // through, via StorageManager.ReadBlock) to a scratch .IMG so ndtool can read the
            // real post-run state - does WPD-CONV:DOM exist there, and with content?
            string dumpDiskPath = Environment.GetEnvironmentVariable("CONVDOM_DUMP_DISK");
            if (!string.IsNullOrEmpty(dumpDiskPath))
            {
                var (dcid, dunit) = _machine.ResolveBootDevice("BD0");
                if (dcid == null)
                {
                    Flush($"[DISKDUMP] could NOT resolve BD0 to a controller - no dump written");
                }
                else
                {
                    long dsize = _machine.StorageManager.GetDeviceSize(dcid, dunit);
                    Flush($"[DISKDUMP] BD0 -> {dcid}:{dunit}, in-memory size {dsize} bytes -> {dumpDiskPath}");
                    byte[] full = new byte[dsize];
                    const int chunk = 1 << 16; // 64 KiB per ReadBlock
                    long pos = 0;
                    while (pos < dsize)
                    {
                        int want = (int)Math.Min(chunk, dsize - pos);
                        byte[] blk = _machine.StorageManager.ReadBlock(dcid, dunit, pos, want);
                        Array.Copy(blk, 0, full, pos, blk.Length);
                        pos += blk.Length;
                        if (blk.Length == 0) break; // guard against a short/zero read at EOF
                    }
                    File.WriteAllBytes(dumpDiskPath, full);
                    Flush($"[DISKDUMP] wrote {pos} bytes of the LIVE post-run pack to {dumpDiskPath} - run ndtool against it");
                }
            }

            Step("exit", 30_000, "N500:", "@");
            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            _nd500if.RegisterTrace = null;
            _bridge?.FlushMonLog();         // the uncapped MON trail, if ND500_MONLOG named one (null on microword lane)
            DumpConsole($"{tag}-realsintran".ToLowerInvariant());
            DumpTrace3022($"{tag}-realsintran".ToLowerInvariant());

            // HARD: the C# MON emulation must not have answered a single call. If it did, whatever
            // this run printed proves nothing about SINTRAN - which is precisely the 2026-08-24
            // failure this test exists to make impossible.
            Assert.That(fakeAnswers, Is.Zero,
                $"the C# SintranEmulation layer answered {fakeAnswers} MON call(s) - this run does NOT " +
                "count toward running under real SINTRAN. Check that the bridge/MonitorCallSink is attached.");

            // HARD: output from the domain with no answers from the ND-100 means something other
            // than SINTRAN produced it. Only meaningful when the domain actually printed - a run
            // blocked before the first MON call legitimately has both numbers at zero, and that is
            // a real (expected, documented) failure to be read from the transcript, not faked away.
            // NOT ON THE MICROWORD LANE: roundTrips is the macro BRIDGE's restart counter, and that
            // lane has no bridge - the microcode takes every 24B/26B itself - so the number is
            // always 0 there. Measured 2026-09-20: both LED-NEW runs on CONT-STORE-10611 did all
            // their work and "failed" on this line alone. The C# layer cannot answer there either.
            if (runIdx == 0 && _microwordAdapter == null)
            {
                Assert.That(roundTrips, Is.GreaterThan(0),
                    "CPU-STAT produced its identity output but ZERO 3MONCO/3WMONCO answers came back " +
                    "over the bus - the output did not come from real SINTRAN.");
            }

            // ── THE DOMAIN MUST ACTUALLY HAVE BEEN PLACED ────────────────────────────────
            // The assertion below only says RUN came back to SOME prompt. "NO WELL DEFINED
            // PROGRAM IN MEMORY" IS a prompt-returning outcome, so a fixture whose domain was
            // never placed passed anyway - and it did: MEASURED 2026-08-31, both LED
            // terminal-type fixtures reported Passed while LED never started, because the LED
            // floppy was not mounted and PLACE-DOMAIN had answered
            //     ERROR IN PLACE SEGMENT.  SEGMENT NAME:
            //     (211160B03-XX-01D:FLOPPY-USER)LED-B03PSEG
            //     DIRECTORY NOT ENTERED
            // A test that cannot fail is not a test. Fifteen domain fixtures share this
            // runner, so the check belongs HERE and not in each of them.
            //
            // THIS MAY TURN OTHER FIXTURES RED, AND THAT IS THE POINT. Any of the fifteen that
            // is currently green for this reason has never placed its domain either, and the
            // suite has been reporting that as success. Ronny chose this knowingly, 2026-08-31.
            // The message names the two usual causes so a red run is actionable rather than a
            // puzzle: missing media, or a directory that was never entered.
            string placedCheck = ConsoleText();
            char[] placedFlat = placedCheck.ToCharArray();
            for (int i = 0; i < placedFlat.Length; i++) placedFlat[i] = (char)(placedFlat[i] & 0x7F);
            string placedSeen = new string(placedFlat);

            Assert.That(placedSeen, Does.Not.Contain("NO WELL DEFINED PROGRAM IN MEMORY"),
                $"[{tag}] RUN found nothing to run - PLACE-DOMAIN never completed, so this test " +
                "measured NOTHING about the domain. Usual causes: the distribution floppy is not " +
                "mounted for this test name, the directory holding the segments was not entered, or a " +
                "library segment the program was linked with is not on the pack. The transcript names it.");

            Assert.That(placedSeen, Does.Not.Contain("ERROR IN PLACE SEGMENT"),
                $"[{tag}] PLACE-DOMAIN could not place a segment. The line after it in the " +
                "transcript names the segment and the reason (typically DIRECTORY NOT ENTERED).");

            // ── THE PROGRAM MUST NOT HAVE DIED ON A MISSING PAGE ─────────────────────────
            // SINTRAN error 022B. The one measured cause in this corpus is the linkage loader
            // "F" attribute - a data segment assigned at run time to a file through MON 412B
            // FSCNT, which the program never opens itself and the OPERATOR must connect before
            // RUN (see the monitorCommands docs). It strikes AFTER the program has started and
            // drawn its screen, so it looks like a fault deep inside the program.
            //
            // WHY IT BELONGS IN THE RUNNER. MEASURED 2026-09-01: LED-FORTRAN and LED-NEW both
            // reported Passed while their entire run was the screen init followed by NO SUCH
            // PAGE, because the marker they wait for ("PL10") is part of that screen init. A
            // marker taken from the program's output proves the program produced OUTPUT - it
            // does not prove the program RAN. Fifteen fixtures share this runner, so the check
            // goes here.
            // THE MESSAGE BELOW USED TO NAME ONE CAUSE AS IF IT WERE THE ONLY ONE, and that was
            // measured wrong on 2026-09-01. It said "if this domain is linked with the loader's
            // F attribute it needs a file connected to 100B", and a reader who followed it would
            // have added an OPEN-FILE step to BM-FILERE that cannot help: FileAsSegment is bit 25
            // of the segment ATT word (Headers/Enums.cs) and it is CLEAR on all 13 :DOM files on
            // the pack - including LED-FORTRAN-A01, whose fixture uses the OPEN-FILE step. So the
            // F attribute is not what the step is fixing, and prescribing it here turned one
            // fixture's working recipe into a diagnosis for fifteen.
            //
            // Both readings are given because the transcript position tells them apart, and the
            // reader has the transcript. A prescription does not survive a second domain; a
            // question does.
            Assert.That(placedSeen, Does.Not.Contain("NO SUCH PAGE"),
                $"[{tag}] the program started and then printed NO SUCH PAGE. Read the transcript " +
                "position before assuming a cause - there are two, and they need different fixes:\n" +
                "  (a) IT ANSWERED US. If it arrives right after we sent input to a program parked " +
                "on MON 1B with no prompt printed, the program read OUR line as a page reference. " +
                "MEASURED for LED-FORTRAN, which read a bare '93' that way. The fix is knowing what " +
                "that program wants on that line - not a file, and not a bare CR.\n" +
                "  (b) IT FAULTED. If it arrives with no input of ours in front of it, a page really " +
                "is missing. A file-as-segment on 100B is ONE cause of that: CREATE-FILE " +
                "(SCRATCH)<name>:DATA,20 at '@', then OPEN-FILE (SCRATCH)<name>:DATA,100,WX via " +
                "monitorCommands, which is what LED-B03 does. Check the domain's ATT word for bit 25 " +
                "before assuming that is the one - on this pack it is clear everywhere.");
            // ── THE PROGRAM'S OWN BANNER MUST HAVE APPEARED (2026-09-02) ─────────────────
            // TIGHTENED from `>= 0` to `== 0`. The old check passed on ANY returned prompt, so
            // runIdx == 1 (the program never printed its banner and RUN merely fell back to the
            // N500: monitor prompt) counted as success. That is the same class of hole the
            // placement/NO-SUCH-PAGE checks above close: a fixture that returns to N500: without
            // its banner never proved the program RAN - it proved the monitor is still alive.
            //
            // Every one of the fifteen fixtures passes a REAL program banner as expectMarker
            // ("CPU type", "ND LINKER, Version B01", "LED:", ...), so runIdx == 0 means "the
            // program identified itself", which is the thing the test claims to measure.
            //
            // THIS MAY TURN FIXTURES RED, AND THAT IS THE POINT - the same as the placement
            // check. Any fixture that was green only via the N500: fallback never ran its domain
            // to the banner, and the log line above ("RUN marker index = ...") already recorded
            // it. If a domain legitimately produces no banner, give it a real one as
            // expectMarker rather than relaxing this back to `>= 0`.
            Assert.That(runIdx, Is.EqualTo(0),
                $"[{tag}] RUN did not reach the program's own banner '{expectMarker}'. runIdx={runIdx} " +
                "(1 = fell back to the N500: monitor prompt without the banner, -1 = timed out). " +
                "Returning to N500: is not the program running - read the transcript for how far it got.");
        }

        // ─────────────────────────────────────────────────────────────────────
        // BUS-INTERFACE COMMAND LADDER (Ronny 2026-07-19: "log what the commands
        // trigger in the nd 500 bus interface and analyse if we are responding
        // correct" + architect build order A1 -> C -> B -> F7 -> F5/F6).
        //
        // Walks the REACHABLE rungs (phase D+ is [TC] - fabricated TAG protocol -
        // so it is intentionally NOT here) and logs the 3022 register-level delta
        // each command produces, so the emitted traffic can be checked against the
        // architect's 3022 expectation column
        // (DOMAIN-HANDLING-TWO-INTERFACE-EXPECTATION-TABLES-2026-07-19.md):
        //   A1 @ND-500      -> CS-load gate (RSTA5 bit9 / ECSLOAD) then swapper. [V gate]
        //   B1 VERSION      -> microprogram read (CS word-1). others ND-100-cached.
        //   B2 WHO-IS-ON    -> EXPECT (no 3022 traffic) - ND-100 tables only. [V]
        //   B3 LIST-ACTIVE-PROCESSES -> EXPECT (no 3022 traffic). [?]
        //   F7 GET-FLAG/SET-FLAG -> RFLAG 100B / SFLAG 101B: the FIRST real MON 60B
        //      round-trip that crosses the interface and returns a value. [V subfn#]
        //   F5 LOOK-AT-HARDWARE INTERFACE -> DIRECT reads of the 3022 registers -
        //      the single best register-map validator. [V]
        // Observational (Step never asserts) - one run yields the full per-command
        // traffic map for analysis; asserts are tightened once the map is confirmed.
        // ─────────────────────────────────────────────────────────────────────
        // ---------------------------------------------------------------------
        // ND-500-MON READ-ONLY INQUIRY COMMANDS (Ronny 2026-07-26).
        // Boots SINTRAN, logs in, enters the ND-500 monitor and runs the four
        // inquiry commands, capturing exactly what the monitor prints:
        //     STATUS                  - monitor/CPU state
        //     VERSION                 - the four version strings (this one is slow:
        //                               its microprogram field drives the CS-load
        //                               retry loop, so it gets its own long budget)
        //     LIST-PROCESS            - the process table
        //     LIST-DOMAIN             - the domain table
        // LIST-PROCESS and LIST-DOMAIN both take an optional name and default to
        // "all", so each is followed by a bare CR to answer the prompt if the
        // monitor asks for one rather than listing everything outright.
        // OBSERVATIONAL: the transcript is the deliverable. The only assertion is
        // that the monitor was reached and came back to its prompt - what the
        // commands PRINT is for reading, not for a brittle string match.
        // ---------------------------------------------------------------------
        [Test]
        public void Nd500_Mon_InquiryCommands_Capture()
        {
            _nd500if.RegisterTrace = AppendTrace3022;
            _busFlushedSeq = -1;

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            int atMon = TypeThenExpect("nd-500", 60_000, "N500:");
            Assert.That(atMon, Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500: (the monitor came up)");
            BusDelta("@ND-500");

            StepBus("status", 60_000, "N500:");
            StepBus("version", 120_000, "N500:");
            StepBus("list-process", 60_000, "N500:", ":");
            StepBus("", 30_000, "N500:");            // bare CR: default = all, if it prompted
            StepBus("list-domain", 60_000, "N500:", ":");
            StepBus("", 30_000, "N500:");            // bare CR: default = all, if it prompted

            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            _nd500if.RegisterTrace = null;
            DumpConsole("mon-inquiry");
            DumpTrace3022("mon-inquiry");
        }

        // ---------------------------------------------------------------------
        // ND-500-MON: START-SWAPPER, THEN EVERY LIST-* COMMAND (Ronny 2026-07-26).
        //
        // START-SWAPPER is the real activation (MICFU 22B StartProcessZero - see
        // Nd500MicrocodeServicer's own decode string), so it runs FIRST: several of
        // the LIST commands report on process 0, which is always the swapper, and
        // they have nothing to say until it exists.
        //
        // Then the whole LIST family from the operations guide
        // (Reference-Manuals/500/ND-500-MON-SETUP-AND-OPERATIONS-GUIDE.md):
        //   LIST-ACTIVE-PROCESSES      LIST-ACTIVE-SEGMENTS <proc>
        //   LIST-DOMAIN (<name>)       LIST-EXECUTION-QUEUE <interval>
        //   LIST-OPEN-FILES            LIST-PROCESS-TABLE-ENTRY <proc>
        //   LIST-SEGMENT-TABLE-ENTRY <no|ALL>
        //   LIST-SWAP-FILE-INFO <no|ALL>
        //   LIST-TABLE <table name>
        //
        // Arguments are supplied INLINE where the guide names one, so the monitor
        // does not stall on a sub-prompt; MonListCmd still follows each with a bare
        // CR, which answers a prompt with its default and is harmless (just a fresh
        // N500:) when the command already completed.
        //
        // OBSERVATIONAL: the transcript is the deliverable. The only assertion is
        // that the monitor came up and returned to its prompt at the end.
        // ---------------------------------------------------------------------
        [Test]
        public void Nd500_Mon_StartSwapperThenAllListCommands_Capture()
        {
            _nd500if.RegisterTrace = AppendTrace3022;
            _busFlushedSeq = -1;

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0),
                "@nd-500 -> N500: (the monitor came up)");
            BusDelta("@ND-500");

            // THE ACTIVATION. Everything below reports on what this starts.
            MonListCmd("start-swapper", 120_000);
            MonListCmd("status", 60_000);

            MonListCmd("list-active-processes", 60_000);
            MonListCmd("list-active-segments 0", 60_000);
            MonListCmd("list-domain", 60_000);
            // LIST-EXECUTION-QUEUE <interval> is a CONTINUOUS MONITOR, not a one-shot list:
            // it re-prints "CURRENT EXECUTING PROCESS : ..." every <interval> and never returns
            // to N500: on its own. MEASURED 2026-07-26: a bare CR does NOT stop it - it ran for
            // the whole remaining budget and starved every command after it. ESC is the escape.
            {
                int at = ConsoleLength();
                Flush("=====[ list-execution-queue 1 ]===== (continuous - ESC to stop)");
                Type("list-execution-queue 1");
                RunFor(20_000);                  // let a few sample lines come out
                _machine.SerialDataOutput(ESC);  // stop the repeating display
                RunUntilAny(at, 30_000, "N500:");
                BusDelta("list-execution-queue 1");
            }
            MonListCmd("list-open-files", 60_000);
            MonListCmd("list-process-table-entry 0", 60_000);
            MonListCmd("list-segment-table-entry all", 90_000);
            MonListCmd("list-swap-file-info all", 60_000);
            MonListCmd("list-table", 60_000);

            int atExit = ConsoleLength();
            Type("exit");
            int back = RunUntilAny(atExit, 30_000, "@");
            _nd500if.RegisterTrace = null;
            DumpConsole("mon-listall");
            DumpTrace3022("mon-listall");

            Assert.That(back, Is.GreaterThanOrEqualTo(0), "EXIT returned to the SINTRAN @ prompt");
        }


        /// <summary>
        /// Dumps EVERY 14B ResidentWrite transfer SINTRAN made, with enough of each transfer's
        /// content to tell page tables from data - the raw material for working out what the
        /// swapper's data segments must map to.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>DeriveSwapperRegions</c> only picks out the FIRST TWO ascending-PFN runs and calls
        /// them the program and data page tables. That was enough to map segment 1, but the
        /// swapper faults on DATA SEGMENT 0 offset 10 (PC=0x0800913B) and on segment 13 offset
        /// 0x4C, and nothing in the message stream carries those mappings - so if the answer
        /// exists anywhere it is in these transfers. This prints all of them so the ones the
        /// two-table heuristic skips become visible.
        /// </para>
        /// <para>
        /// Each line: the ND-500 destination, the byte count, whether the payload is entirely
        /// zero, and the first 12 words. A run of strictly ascending non-zero values is flagged
        /// as PFN-TABLE with its implied physical base, since that is the shape
        /// DeriveSwapperRegions looks for.
        /// </para>
        /// </remarks>
        /// <param name="label">Tag for the emitted section.</param>
        private void DumpResiwrTransfers(string label)
        {
            var log = _nd500if.Servicer.ResiwrLog;
            Flush($"===== RESIWR TRANSFERS [{label}] - {log.Count} transfer(s) =====");
            for (int i = 0; i < log.Count; i++)
            {
                uint dest = log[i].destNd500;
                uint nrbyt = log[i].nrbyt;
                uint words = nrbyt / 2;

                // Read through the CPU so we see what the ND-500 side sees.
                bool allZero = true;
                for (uint w = 0; w < words && allZero; w++)
                {
                    if (ReadNd500Word(dest + w * 2) != 0)
                    {
                        allZero = false;
                    }
                }

                // Ascending-PFN run detection, the same shape DeriveSwapperRegions keys on.
                uint w0 = words > 0 ? ReadNd500Word(dest) : 0;
                uint ascending = 0;
                if (w0 != 0)
                {
                    ascending = 1;
                    while (ascending < words && ReadNd500Word(dest + ascending * 2) == w0 + ascending)
                    {
                        ascending++;
                    }
                }

                var sb = new StringBuilder();
                sb.Append($"  [{i,2}] dest=0x{dest:X6} bytes={nrbyt,6} ");
                sb.Append(allZero ? "ZERO        " : "data        ");
                if (ascending >= 3)
                {
                    sb.Append($"PFN-TABLE pfn0=0x{w0:X4} run={ascending} -> phys 0x{w0 << 11:X8}  ");
                }
                for (uint w = 0; w < 12 && w < words; w++)
                {
                    sb.Append($"{ReadNd500Word(dest + w * 2):X4} ");
                }
                Flush(sb.ToString().TrimEnd());

                // NOTE: an earlier version also printed every non-zero word of the transfers
                // that are neither all-zero nor PFN tables (i.e. [42] and [43]). It CRASHED the
                // test host - the ND-500 run thread is live while this walks MPM, and the extra
                // pass over ~1100 words is enough to lose that race. Decode those two transfers
                // offline from a memory snapshot instead of widening this loop.
            }
        }

        /// <summary>
        /// Reads one 16-bit big-endian word of ND-500 PHYSICAL memory.
        /// </summary>
        /// <param name="byteAddress">ND-500 physical byte address (a RESIWR destination).</param>
        /// <returns>The word.</returns>
        /// <remarks>
        /// PHYSICAL, not virtual. RESIWR destinations are physical addresses, and once the
        /// swapper mapping is installed a virtual read of one traps - MEASURED: reading these
        /// through CpuND500.ReadVirtualMemory raised a protection violation and killed the run.
        /// ReadMpmByte is the accessor DeriveSwapperRegions itself uses on the same addresses.
        /// </remarks>
        private uint ReadNd500Word(uint byteAddress)
        {
            if (_nd500cpu != null)
            {
                return ((uint)_nd500cpu.ReadMpmByte(byteAddress) << 8)
                    | _nd500cpu.ReadMpmByte(byteAddress + 1);
            }
            return ((uint)_nd500if.ReadSharedMemoryByte(byteAddress) << 8)
                | _nd500if.ReadSharedMemoryByte(byteAddress + 1);
        }

        /// <summary>
        /// Attaches a REAL <see cref="CpuND500"/> to the 3022 from inside a test body, for the
        /// cases that need something to actually EXECUTE a started process.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>_useRealCpu</c> is a compile-time-ish field read in SetUp, so a single test cannot
        /// opt in through it. This does the same wiring later, which is equivalent: SetUp only
        /// builds the machine and loads the bootstrap - no emulated cycles run until the test
        /// body starts pumping.
        /// </para>
        /// <para>
        /// WHY IT MATTERS: with no CPU attached, the servicer answers a 23B start with its
        /// pre-CPU placeholder and nothing ever runs the swapper, so SINTRAN correctly reports
        /// "The Swapper stopped". That is a property of the harness mode, NOT of the load.
        /// </para>
        /// </remarks>
        // NOTE (2026-09-26): CpuBase's file trace (ND500_TRACE_FILE / SetTraceFileRange, the
        // TestMON_CompilePath instrument) was tried on this lane and wrote a header-only file for a
        // run that demonstrably executed the traced range - why is not understood, so it is NOT
        // offered here. The per-instruction record on this lane is the ITRACE ring
        // (ND500_ITRACE_DEPTH / ND500_ITRACE_WINDOW / ND500_TRACE_FREEZE, armed above), which is
        // measured to work.

        private void AttachRealNd500CpuNow()
        {
            var nd500mem = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, Nd500MemBytes - 1, "RAM").Build();
            _nd500cpu = new CpuND500(new RetroCore.CPU.ND500.Registers(), nd500mem);
            // Arm the demand-event ring so DumpDemandTrail can report the demand/grow counters and the
            // per-event trail. Opt-in via RETROCORE_ND500_DEMAND_TRAIL=<depth> so other tests/sessions
            // that share this fixture are unaffected. (2026-09-10; the ASI demand-zero it was built to verify was removed 2026-09-18.)
            { var _dtd = Environment.GetEnvironmentVariable("RETROCORE_ND500_DEMAND_TRAIL"); if (!string.IsNullOrEmpty(_dtd) && int.TryParse(_dtd, out var _dtdN)) _nd500cpu.DemandTrailDepth = _dtdN; }
            // Physical-write watch on the PS_ASI PTE table pages (psn11 0x007FC800 / psn12 0x007FB000),
            // opt-in via RETROCORE_ND500_PHYSWATCH_ADDR (hex) + _SPAN (hex bytes). Captures each store's
            // physical address, value and the C# writer stack, to answer whether SINTRAN's psn12 PTE store
            // lands where our MMU reads it. (2026-09-10, residency store/read-address mismatch dig.)
            { var _pw = Environment.GetEnvironmentVariable("RETROCORE_ND500_PHYSWATCH_ADDR"); if (!string.IsNullOrEmpty(_pw)) { RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddr = Convert.ToUInt32(_pw, 16); var _pws = Environment.GetEnvironmentVariable("RETROCORE_ND500_PHYSWATCH_SPAN"); RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchSpan = string.IsNullOrEmpty(_pws) ? 0x100u : Convert.ToUInt32(_pws, 16); RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchMax = 4000; RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchLog.Clear(); } }
            _bridge = _nd500if.AttachRealCpu(_nd500cpu, startRunThread: true);
            // ALL-SOURCE MPM write watch (RAM level): the only hook that sees Port A (ND-100),
            // Port B (ND-500) and direct C# writes to the same cell. Armed on the psn12 PTE cell to
            // catch the writer of 0 that clears 0x0FDC after the populate (the refault/eviction).
            // Opt-in via RETROCORE_ND500_RAMWATCH_ADDR (hex machine addr) + _SPAN. (2026-09-10.)
            { var _rw = Environment.GetEnvironmentVariable("RETROCORE_ND500_RAMWATCH_ADDR"); if (!string.IsNullOrEmpty(_rw)) { var _ram = (RetroCore.CPU.ND500.SharedMemory.WriteWatchRam)_nd500cpu.PteProbeMpmRam(); if (_ram != null) { var _off = _ram.WatchWriteAtMachineAddress(Convert.ToUInt32(_rw, 16)); var _rws = Environment.GetEnvironmentVariable("RETROCORE_ND500_RAMWATCH_SPAN"); _ram.WatchWriteSpan = string.IsNullOrEmpty(_rws) ? 8u : Convert.ToUInt32(_rws, 16); _ram.WatchWriteMax = 60000; _ram.WatchWriteLog.Clear(); Flush($"[RAMWATCH] armed machineAddr=0x{Convert.ToUInt32(_rw, 16):X8} -> offset=0x{_off:X8} span=0x{_ram.WatchWriteSpan:X} ramInstance={_ram.InstanceId}"); } } }
        }

        /// <summary>
        /// Runs one monitor command and makes sure we are back at an N500: prompt.
        /// </summary>
        /// <param name="cmd">The command line to type.</param>
        /// <param name="timeoutMs">Budget for the command itself.</param>
        /// <remarks>
        /// A command that wants an argument we did not supply answers with its own
        /// sub-prompt instead of N500:. Rather than encode which commands prompt -
        /// that is part of what this capture is FOR - the bare CR afterwards takes
        /// the default in that case and is a harmless no-op otherwise. Up to two,
        /// because a couple of the LIST commands ask twice.
        /// </remarks>
        private void MonListCmd(string cmd, int timeoutMs)
        {
            int done = StepBus(cmd, timeoutMs, "N500:");
            for (int retry = 0; retry < 2 && done < 0; retry++)
            {
                done = Step("", 30_000, "N500:");   // bare CR = accept the default
            }
        }

        // ---------------------------------------------------------------------
        // THE SAME LADDER, BUT WITH A REAL CpuND500 ATTACHED.
        //
        // The no-CPU run reports "The Swapper stopped" after START-SWAPPER. The
        // 3022 trace shows the LOAD itself completed - 44 ResidentWrite page
        // transfers, then 21B RegisterWrite (the register image), then 23B
        // StartProcess, all answered - and LIST-SEGMENT-TABLE-ENTRY shows the
        // SWAPPER-K:PSEG/:DSEG segments in place at the right sizes. So the load is
        // not what fails; there is simply nothing to EXECUTE the started process,
        // and SINTRAN says so accurately.
        //
        // This variant attaches a real CPU so the start has something to run, and
        // re-runs the same commands. The decisive check is documented in
        // ND-60.136.04A section 8.10.10.4: "The swapper will always run as process
        // number zero" - so a successful start must make process 0 appear in
        // LIST-ACTIVE-PROCESSES.
        // ---------------------------------------------------------------------
        [Test]
        public void Nd500_Mon_StartSwapperThenAllListCommands_RealCpu_Capture()
        {
            AttachRealNd500CpuNow();

            _nd500if.RegisterTrace = AppendTrace3022;
            _busFlushedSeq = -1;

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");

            Assert.That(TypeThenExpect("nd-500", 90_000, "N500:"), Is.GreaterThanOrEqualTo(0),
                "@nd-500 -> N500:");
            BusDelta("@ND-500");

            MonListCmd("start-swapper", 120_000);
            DumpResiwrTransfers("after start-swapper");
            MonListCmd("status", 60_000);
            MonListCmd("list-active-processes", 60_000);
            MonListCmd("list-process-table-entry 0", 60_000);
            MonListCmd("list-segment-table-entry all", 90_000);

            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            _nd500if.RegisterTrace = null;
            DumpConsole("mon-listall-realcpu");
            DumpTrace3022("mon-listall-realcpu");
            Flush(Nd500StateLine("after the ladder"));
        }

        [Test]
        public void Nd500_BusInterface_CommandLadder_Capture()
        {
            _nd500if.RegisterTrace = AppendTrace3022; // capture 3022 register-level activity
            _busFlushedSeq = -1;

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");
            BusDelta("(pre-@ND-500 baseline)");

            // A1: first interface contact - the CS-load path. Proves A1 CLEARED (my TERM5 fix).
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");
            BusDelta("@ND-500 (A1: CS-load + swapper)");

            // B: read-only status. VERSION's microprogram field triggers the CS-load retry loop
            // (Bug-B residual) which can take ~60s before it prints all four versions - give it room
            // so its traffic is not mis-attributed to the next command. B2/B3 = ND-100-cached (~none).
            StepBus("version", 120_000, "N500:");
            StepBus("who-is-on", 30_000, "N500:");
            StepBus("list-active-processes", 30_000, "N500:");

            // F7: the FIRST real bus round-trip (RFLAG=100B / SFLAG=101B MON 60B). Supply the process
            // number inline (our own SYSTEM process = 1) so it does not stall on the "Process number:"
            // prompt; this is the smallest transaction that actually crosses the interface + returns.
            StepBus("get-flag 1", 30_000, "N500:");
            StepBus("set-flag 1 0", 30_000, "N500:");
            StepBus("get-flag 1", 30_000, "N500:"); // read back the flag we just set

            // F5: direct 3022 register-map dump - the best register-map validator.
            StepBus("look-at-hardware interface", 60_000, "N500:");

            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            _nd500if.RegisterTrace = null;
            DumpConsole("busladder");
            DumpTrace3022("busladder");
        }

        /// <summary>UNGRADED raw hex dump of a 5MPM window region (offset from SharedMemoryStart =
        /// ND-100 byte 0x420000), via the interface's own ReadSharedMemoryByte. 16 bytes/line, labelled
        /// with the absolute ND-100 byte address. Field meanings are DELIBERATELY not inferred - this
        /// is a carve seed (architect's guard: line the bytes up, do not guess the layout).</summary>
        private void DumpMpmRaw(uint offset, int length, string label)
        {
            uint baseAddr = _nd500if.SharedMemoryStart;
            Flush($"    [MPM RAW {label}] base=0x{baseAddr + offset:X8} (window offset 0x{offset:X4}), {length} bytes:");
            var sb = new StringBuilder();
            for (int i = 0; i < length; i += 16)
            {
                sb.Clear();
                sb.Append($"      0x{baseAddr + offset + (uint)i:X8}  ");
                for (int j = 0; j < 16 && i + j < length; j++)
                    sb.Append($"{_nd500if.ReadSharedMemoryByte(offset + (uint)(i + j)):X2} ");
                Flush(sb.ToString().TrimEnd());
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        // F6 RAW CAPTURE (architect 2026-07-19: "capture F6 raw FIRST, don't wait for the format
        // carve"). Runs LIST-TABLE LAST-N500-MSG (the monitor's own rendering of its last-64-message
        // ring, ND-60.136 section 8.10.9.1) AND dumps the raw 5MPM mailbox bytes we captured messages
        // at (offsets 0xE30 and 0x4130 - the ReadMicroVersion/ResidentRead poll sites), so the carver
        // can match real bytes against the ring structure instead of reconstructing cold. EXPLICITLY
        // UNGRADED - no field meanings inferred; the diff only answers "are the monitor's ring and our
        // captured writes the same events?". Hand the output to the 3022 carve bundle.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd500_F6_MessageRing_RawCapture()
        {
            _nd500if.RegisterTrace = AppendTrace3022;
            _busFlushedSeq = -1;

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");

            // Provoke a couple of background polls so the ring + mailbox have fresh content, then
            // snapshot the raw mailbox BEFORE and AFTER the ring dump.
            StepBus("version", 120_000, "N500:");
            DumpMpmRaw(0x0E00, 256, "pre-ring @0xE30 site");
            DumpMpmRaw(0x4100, 256, "pre-ring @0x4130 site");

            // F6: the monitor's own last-64-message ring. LIST-TABLE may prompt for an output file -
            // answer with an empty CR to render to the terminal.
            Step("list-table last-n500-msg", 60_000, "OUTPUT", "N500:");
            Step("", 60_000, "N500:");
            BusDelta("list-table last-n500-msg");

            DumpMpmRaw(0x0E00, 256, "post-ring @0xE30 site");
            DumpMpmRaw(0x4100, 256, "post-ring @0x4130 site");

            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            _nd500if.RegisterTrace = null;
            DumpConsole("f6ring");
            DumpTrace3022("f6ring");
        }

        // ─────────────────────────────────────────────────────────────────────
        // PHASE C (ND500-DOMAIN-HANDLING-TEST-COMMAND-SEQUENCE.md / architect's
        // "cheapest green rung"): domain lookup WITHOUT execution - pure ND-100
        // file system, ZERO interface traffic, no carve or microengine needed.
        //   C1 LIST-DOMAIN on a virgin user  -> DESCRIPTION FILE ERROR / NO SUCH
        //      FILE NAME (clean negative control - the description-file path fails
        //      CLEANLY, not silently).
        //   C2 an over-16-char domain name   -> TOO LONG PARAMETER (parser check).
        //   C3 LIST-DOMAIN (FLOPPY-USER)      -> LINKAGE-LOAD-H02 (positive control -
        //      the domain we ndtool-copied onto the SMD pack is visible).
        // Observational capture; the exact strings feed the B/C asserts pass.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd500_PhaseC_DomainLookup_Capture()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached RUNNING");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "login prompt");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty pw -> @");
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0), "@nd-500 -> N500:");

            // C1: virgin user (UTILITY has no ND-500 description file). LIST-DOMAIN may prompt for
            // an OUTPUT FILE - the trailing empty CR answers it to the terminal if so.
            Step("list-domain (utility)", 30_000, "NO SUCH", "ERROR", "OUTPUT FILE", "N500:");
            Step("", 20_000, "N500:");
            // C2: >16-char domain name -> parser length check.
            Step("nd-500-linkage-loader", 30_000, "TOO LONG", "N500:");
            // C3: positive control - the ndtool-placed domain under FLOPPY-USER.
            Step("list-domain (floppy-user)", 30_000, "LINKAGE-LOAD", "OUTPUT FILE", "N500:");
            Step("", 20_000, "N500:");

            int atExit = ConsoleLength();
            Type("exit");
            RunUntilAny(atExit, 30_000, "@");
            DumpConsole("phasec");
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 2+3: the full operator flow, captured. Boots, logs in as
        // SYSTEM, enters the ND-500 monitor, runs status + start-swapper, and
        // dumps the console transcript plus ND-500 state snapshots to a file.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void FullFlow_Login_Nd500_Status_StartSwapper_Capture()
        {
            // 1) boot to the running banner
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");

            // 2) ~1 s settle, then ESC wakes the login prompt
            RunFor(1000);
            _machine.SerialDataOutput(ESC);

            // 3) "ENTER " -> user "system"
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "login prompt 'ENTER' appeared after ESC");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "typed user, reached 'PASSWORD:'");

            // 4) empty password (just CR) -> the "@" command prompt
            int atPw = ConsoleLength();
            Type(""); // CR only, no password on this image
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password accepted, reached the '@' command prompt");

            // 5) @nd-500 -> the N500: monitor prompt
            Assert.That(TypeThenExpect("nd-500", 60_000, "N500:"), Is.GreaterThanOrEqualTo(0),
                "@nd-500 entered the ND-500 monitor (N500:)");
            TestContext.Out.WriteLine(Nd500StateLine("after @nd-500"));

            // From here on this is a DIAGNOSTIC CAPTURE: each ND-500 command may
            // stall (the interrupt/completion handshake is under investigation), so
            // we do NOT throw mid-flow - we record each step's outcome, keep going,
            // and ALWAYS dump the full transcript at the end. Soft asserts at the
            // very end so a stall still yields a complete captured transcript.
            int statusDone, startDone, stopped;
            try
            {
                // 6) status -> CS load + swapper load + flag dump (the 3022/MPM traffic)
                //    INSTRUMENTED: log every level-12 / STATUS transition to pinpoint the stall.
                int atStatus = ConsoleLength();
                Type("status");
                TestContext.Out.WriteLine("--- level-12 trace during 'status' (repark-on-spin ON) ---");
                // FINDINGS (2026-07-18), status stalls at "> Loading Control Store", never
                // reaches "Loading Swapper":
                //  - MICFU stays NULL the whole loop => the CS load is a REGISTER/TAG-level
                //    operation (DATA writes), NOT a mailbox message - the CPU/servicer is not
                //    involved, so this is NOT the swapper-alive mailbox chain.
                //  - STATUS oscillates locked(0x20)<->idle(0x00)/finished(0x08) forever.
                //  - Level-12 delivery is proven good (caught 3022.L12=1 AND ND100.aggL12=1).
                //  - The octobus master-clear bug (nd500Cpu.Reset leaves stopMode=NONE, PC=0,
                //    CpuND500.ProcessControl.cs:42-43) IS present in the 3022 path, but emulating
                //    its fix here (repark-on-spin) did NOT resolve this stall - the CS-load loop
                //    is CPU-independent. So the root cause is the register/TAG-level CS-load
                //    protocol in the ND500IF (ND500-CS-LOAD-TRACE domain), a SEPARATE bug.
                // Repark stays ON (harmless, and documents the ruled-out hypothesis).
                _reparkOnSpin = true;
                _nd500if.RegisterTrace = AppendTrace3022; // capture the 3022 register-level state machine during status
                statusDone = RunUntilAnyInstrumented(atStatus, 60_000, "N500:", "Loading Swapper");
                TestContext.Out.WriteLine(Nd500StateLine("after status"));

                // 7) start-swapper -> no visible output; wait for the prompt to return
                int atStart = ConsoleLength();
                Type("start-swapper");
                startDone = RunUntilAny(atStart, 60_000, "N500:");
                TestContext.Out.WriteLine(Nd500StateLine("after start-swapper"));

                // 8) LIST-ACTIVE-PROCESSES - the diagnostic that showed magic 0 / no name by hand
                int atList = ConsoleLength();
                Type("list-active-processes");
                RunUntilAny(atList, 30_000, "N500:");

                // 9) GRACEFUL SHUTDOWN (do NOT just stop pumping the machine):
                //    exit the ND-500 monitor back to the "@" command prompt, then
                //    stop-system to halt SINTRAN cleanly. stop-system ends on a WAIT
                //    with IONI off - the CPU stops and the RUN indicator goes off.
                int atExit = ConsoleLength();
                Type("exit");
                RunUntilAny(atExit, 30_000, "@");

                // Fixed 2026-07-30, same defect as the octobus harness: this used to scan the
                // CONSOLE for "RUN indicator is off" / "CPU stopped" / "WAIT instruction". Those
                // are the wording of a Logger.Dbg() line in our own ND-100 WAIT handler
                // (Instructions.SystemControlInstructions.cs:391), not SINTRAN output, and
                // Logger never feeds _console. The check could not pass, and a SUCCESSFUL
                // stop-system halts the CPU so it prints nothing more anyway. The real
                // observable is the run state leaving RUN (OPCOM = front panel RUN off).
                // This class is [Explicit], which is why the broken assert below stayed hidden.
                int atStop = ConsoleLength();
                Type("stop-system");
                stopped = RunUntilStopped(30_000);
            }
            finally
            {
                _nd500if.RegisterTrace = null; // detach the trace hook
                DumpConsole("fullflow");
                DumpTrace3022("fullflow");
            }

            // Soft outcome summary (never hides a captured transcript behind a throw).
            TestContext.Out.WriteLine($"OUTCOME: status={(statusDone >= 0 ? "OK" : "STALL")} "
                + $"start-swapper={(startDone >= 0 ? "OK" : "STALL")} "
                + $"stop-system={(stopped >= 0 ? "OK" : "STALL")}");

            Assert.That(statusDone, Is.GreaterThanOrEqualTo(0), "status returned to the N500: prompt");
            Assert.That(startDone, Is.GreaterThanOrEqualTo(0), "start-swapper returned to the N500: prompt");
            Assert.That(stopped, Is.GreaterThanOrEqualTo(0), "stop-system halted SINTRAN cleanly (RUN indicator off)");
        }

        /// <summary>Write the full captured console transcript to a scratchpad file and echo it to
        /// the test output, so the run can be analysed off a fixed capture.</summary>
        /// <summary>Write the captured 3022 register-level state-machine trace (Bug B) to a
        /// scratchpad file and echo the tail to the test output.</summary>
        private void DumpTrace3022(string tag)
        {
            string[] lines;
            lock (_traceLock) lines = _trace3022.ToArray();
            TestContext.Out.WriteLine($"----- 3022 register-level trace ({tag}); {lines.Length} kept (cap {Trace3022Cap}) -----");
            // Echo the last 120 lines so the loop pattern is visible in the console.
            int start = lines.Length > 120 ? lines.Length - 120 : 0;
            for (int i = start; i < lines.Length; i++)
                TestContext.Out.WriteLine(lines[i]);
            try
            {
                string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"sintran-3022-trace-{tag}.txt");
                File.WriteAllLines(outPath, lines);
                TestContext.Out.WriteLine($"(full 3022 trace written to {outPath})");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"(could not write 3022 trace file: {ex.Message})");
            }
        }

        private void DumpConsole(string tag)
        {
            string text = ConsoleText();
            TestContext.Out.WriteLine($"----- captured console ({tag}) -----");
            TestContext.Out.WriteLine(text);
            try
            {
                string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"sintran-boot-capture-{tag}.txt");
                File.WriteAllText(outPath, text);
                TestContext.Out.WriteLine($"(transcript written to {outPath})");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"(could not write transcript file: {ex.Message})");
            }
        }

        // ── ND-100 CODE DUMP [ND100_CODEDUMP=<octalWordAddr>[:<words>][,<octalWordAddr>[:<words>]]]
        //
        // WHY IT EXISTS [2026-09-23]. The MPM watch's register snapshot named ENT0's caller as
        // L=0o34320, and the next question - what does that caller feed ENT0 - is a READING job,
        // not another measurement. Reading it needs the words at that address, and they cannot
        // come from a distribution floppy: 0o34320 is an address in the RUNNING resident core.
        // So take them from the machine that is running.
        //
        // ALWAYS INCLUDE A CONTROL, and this instrument makes that cheap by taking a list. Dump a
        // region whose contents you ALREADY KNOW alongside the unknown one. ENT0 at 0o11302 is the
        // control here: it is measured to be a byte-copy loop, so if its dump does not disassemble
        // into one, the dump is wrong - wrong address space, wrong mapping, wrong unit - and
        // nothing read out of the unknown region can be trusted either. Without the control a
        // plausible-looking listing of the wrong memory is indistinguishable from the answer.
        //
        // UNITS, because this is where these go wrong: the knob takes ND-100 WORD addresses in
        // OCTAL (the unit SINTRAN quotes, and the unit a PC/L register holds). ISystemBus
        // .ReadMemory16 takes a BYTE address, so the dump doubles it.
        //
        // BYTE ORDER: the .bin is written LOW BYTE FIRST, because that is what nd100-dis reads.
        // MEASURED 2026-09-23, and it had to be - I wrote high-byte-first on the strength of a
        // comment I had talked myself into, and ENT0 came out as `AND I ,B ,X -64` / `STZ` noise.
        // The word at 0o11302 is really 0o146167 (`RADD CLD ST DX`); high-byte-first made
        // nd100-dis read it as 0o73714. Swapping the pair turns the region into a five-word loop
        // closing with `JMP -4 -> 011302`, which is exactly the five addresses the MPM watch
        // measured with near-equal hit counts. Do not "tidy" this to big-endian.
        //
        // KNOWN LIMITATION, stated because a listing always looks plausible: the translation uses
        // the CURRENT page table at dump time, and every ND-100 level has its own. A region that
        // belongs to a different level than the one current at the end of the run WILL translate
        // (silently, to that level's physical cell) and disassemble into something that reads like
        // code and is not. ENT0 at 0o11302 comes out right; 0o34320 did NOT (0o34317 has to be a
        // JPL for L to hold 0o34320, and it disassembles as STZ). A passing control certifies the
        // range it covers, NOT the whole dump.
        /// <param name="when">
        /// A short tag for WHEN this dump was taken ("end-of-run", "at-write"). It goes in the log
        /// line AND in the .bin filename, so two dumps of the same address taken at different
        /// moments cannot overwrite each other. That matters more than it sounds: the whole point
        /// of the at-the-moment capture is to DIFF it against the end-of-run one, and a shared
        /// filename would silently compare a file with itself.
        /// </param>
        /// <summary>One entry-watch row. Octal throughout - the radix SINTRAN quotes.</summary>
        /// <summary>
        /// Prints the ND-100 monitor-call trail collected when <c>ND100_MON_TRACE_ALL=1</c>.
        /// </summary>
        /// <remarks>
        /// Reads only the ND-100 SINTRAN layer, which exists whichever ND-500 engine runs, so this
        /// MUST NOT be called from inside <c>if (_nd500cpu != null)</c>. It was, until 2026-09-25,
        /// and printed nothing on the microword lane while printing 4301 calls on the functional
        /// one - which reads as "the ND-100 made no monitor calls" on exactly the lane where the
        /// failure under investigation lives.
        ///
        /// <para>The trail records A on ENTRY to each call. SINTRAN returns its status in A on
        /// RETURN, so this names WHICH calls happened and never which one failed.</para>
        /// </remarks>
        private void DumpNd100MonitorCallTrail()
        {
            var nd100 = _machine?.cpu as RetroCore.CPU.ND100.CpuND100;
            if (nd100?.sintran == null)
            {
                Flush("[MONALL] ND-100 CPU or SINTRAN layer unavailable - trail NOT collected");
                return;
            }
            if (nd100.sintran.AllMonCount == 0)
            {
                // Say WHY it is empty. An empty trail with no explanation reads as
                // "no monitor calls happened", which would be a confident false negative.
                Flush("[MONALL] empty - set ND100_MON_TRACE_ALL=1 to collect it");
                return;
            }
            // AllMonCallsInOrder() unwraps the ring, so this is oldest-first even after a wrap.
            // Say the TOTAL as well as the shown count: if they differ, the earliest calls are
            // gone, not the latest.
            var mon = nd100.sintran.AllMonCallsInOrder();
            Flush($"[MONALL] {mon.Count} shown of {nd100.sintran.AllMonCount} "
                + "ND-100 monitor calls (ring keeps the LAST ones)");
            for (int i = 0; i < mon.Count; i++)
                Flush("  " + mon[i]);
        }

        private static string FormatEntry(RetroCore.CPU.ND100.CpuND100.DiagEntry e)
            => $"  from 0o{Convert.ToString(e.FromPc, 8)}"
             + $" -> 0o{Convert.ToString(e.ToPc, 8)}"
             + $"  L=0o{Convert.ToString(e.L, 8)}"
             + $" A=0o{Convert.ToString(e.A, 8)}"
             + $" D=0o{Convert.ToString(e.D, 8)}"
             + $" T=0o{Convert.ToString(e.T, 8)}"
             // A level change means FromPc is an interrupted instruction, not a call site.
             + (e.Pil == e.PrevPil
                 ? $" pil={e.Pil}"
                 : $" pil={e.PrevPil}->{e.Pil} LEVEL SWITCH - FromPc is NOT a caller")
             + $" X=0o{Convert.ToString(e.X, 8)}"
             + $" B=0o{Convert.ToString(e.B, 8)}"
             // 0 is a REAL value for a frame word; only the sentinel means "not read".
             + (e.FrameWord == 0xFFFFFFFFu
                 ? "  [B+off]=<no translation>"
                 : $"  [B+off]=0o{Convert.ToString((int)e.FrameWord, 8)}")
             // The instruction word AT the landing PC, when ND100_ENTRYWATCH_WORD asked for it.
             // Same sentinel rule: 0 is a real word, 0xFFFFFFFF means it was not read.
             + (e.Word == 0xFFFFFFFFu ? "" : $"  word=0o{Convert.ToString((int)e.Word, 8)}")
             + $"  @instr {e.Instr}\n";

        private void DumpNd100Code(string when = "end-of-run")
        {
            string spec = Environment.GetEnvironmentVariable("ND100_CODEDUMP");
            if (string.IsNullOrWhiteSpace(spec))
                return;

            var cpu = _machine?.cpu as RetroCore.CPU.ND100.CpuND100;
            if (cpu == null || cpu.Bus == null)
            {
                // A knob that can be ignored must say when it is - same rule as MPMWATCH above.
                Flush($"[CODEDUMP {when}] NOT TAKEN although ND100_CODEDUMP='{spec}' is set: no ND-100 CPU "
                    + "or no bus on this path. Nothing was read - an empty result is about the "
                    + "harness, not the machine.");
                return;
            }

            string[] regions = spec.Split(',');
            for (int r = 0; r < regions.Length; r++)
            {
                string[] bits = regions[r].Trim().Split(':');
                if (bits.Length == 0 || bits[0].Trim().Length == 0)
                    continue;

                uint wordAddr;
                int words;
                int pil;
                try
                {
                    wordAddr = Convert.ToUInt32(bits[0].Trim(), 8);   // OCTAL word address
                    words = bits.Length > 1 && bits[1].Trim().Length > 0
                        ? Convert.ToInt32(bits[1].Trim(), 8) : 64;
                    // THIRD FIELD: the LEVEL whose page table to translate through, decimal.
                    // A logical code address means nothing without one - see the per-level trap
                    // in the header comment. -1 (the default) means "whatever level is current",
                    // which is only right for a region that is level-independent.
                    pil = bits.Length > 2 && bits[2].Trim().Length > 0
                        ? int.Parse(bits[2].Trim()) : -1;
                }
                catch (Exception ex)
                {
                    Flush($"[CODEDUMP {when}] region '{regions[r]}' is not a valid octal addr[:octalCount] - {ex.Message}");
                    continue;
                }
                if (words <= 0 || words > 4096) words = 64;

                // TRANSLATE - a PC/L register holds a LOGICAL address and SINTRAN's code is paged,
                // so reading the bus at the raw number reads whatever physical cell happens to
                // carry that number. MEASURED 2026-09-23: the first version of this dump skipped
                // the translation, and ENT0 at 0o11302 came back as STZ/IOX/FSB noise instead of
                // the copy loop it is known to be. That is the control doing its job - see the
                // header comment. Translation uses the CURRENT page table, so a region belonging
                // to a level that is not current at dump time will fail to translate and say so
                // rather than return a plausible wrong word.
                byte[] raw = new byte[words * 2];
                int untranslated = 0;
                var sb = new System.Text.StringBuilder();
                sb.Append($"[CODEDUMP {when}] {words} words from ND-100 word 0o{Convert.ToString(wordAddr, 8)}"
                    + $" (logical, translated through {(pil < 0 ? "the CURRENT" : "PIL " + pil + "'s")}"
                    + " page table):\n");
                for (int i = 0; i < words; i++)
                {
                    int phys = pil < 0
                        ? cpu.DiagTranslatePcSafe((ushort)(wordAddr + (uint)i))
                        : cpu.DiagTranslatePcAtLevelSafe((ushort)(wordAddr + (uint)i), pil);
                    if (phys < 0)
                    {
                        untranslated++;
                        if ((i % 8) == 0)
                            sb.Append($"  0o{Convert.ToString(wordAddr + (uint)i, 8),-8}");
                        sb.Append(" ??????");
                        if ((i % 8) == 7) sb.Append('\n');
                        continue;
                    }
                    ushort w = cpu.Bus.ReadMemory16((uint)phys * 2);
                    // LOW BYTE FIRST - see the byte-order note in the header comment. This is
                    // measured against nd100-dis, not assumed.
                    raw[i * 2] = (byte)(w & 0xFF);
                    raw[i * 2 + 1] = (byte)(w >> 8);
                    if ((i % 8) == 0)
                        sb.Append($"  0o{Convert.ToString(wordAddr + (uint)i, 8),-8}");
                    sb.Append(' ').Append(Convert.ToString(w, 8).PadLeft(6, '0'));
                    if ((i % 8) == 7) sb.Append('\n');
                }
                if ((words % 8) != 0) sb.Append('\n');
                if (untranslated > 0)
                    sb.Append($"  !! {untranslated} of {words} words did NOT translate through the "
                        + "current page table and are ?????? above (written as 0 in the .bin). "
                        + "They belong to a level that is not current at dump time - do not read "
                        + "the disassembly across them.\n");
                Flush(sb.ToString());

                try
                {
                    string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                        $"nd100-code-{Convert.ToString(wordAddr, 8)}-{when}.bin");
                    System.IO.File.WriteAllBytes(path, raw);
                    // -s is a word OFFSET INTO THE FILE, not an address. Passing the address there
                    // seeks past the end of a short dump and prints only the header, which reads
                    // exactly like "the tool found no instructions". [2026-09-23]
                    Flush($"[CODEDUMP {when}] raw image written: {path}"
                        + $"  (disassemble with: nd100-dis -a -b 0{Convert.ToString(wordAddr, 8)}"
                        + $" -s 0 -n {words} <file> - the LEADING ZERO on -b is what makes it octal,"
                        + " and -s is a file OFFSET, not an address)");
                }
                catch (Exception ex)
                {
                    Flush($"[CODEDUMP {when}] could not write the raw image: {ex.Message}");
                }
            }
        }

    }
}
