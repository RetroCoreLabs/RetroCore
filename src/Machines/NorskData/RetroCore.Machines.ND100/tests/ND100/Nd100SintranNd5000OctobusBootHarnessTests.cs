//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100SintranNd5000OctobusBootHarnessTests.cs
// PURPOSE: The OCTOBUS analog of Nd100SintranNd500BootHarnessTests. Boots the SAME
//          SINTRAN III L pack, logs in, enters the ND-500 monitor and drives
//          status / start-swapper / list-active-processes - but the ND-500/5000
//          side is the OCTOBUS path (an ND-5000 SAMSON CPU coupled via NDBusOctobus
//          + ND100Machine.AttachNd5000Cpu), with NO ND500 3022 (NDBusND500IF)
//          registered at all. Headless, captured for analysis.
//
//   WHY: the 3022 harness (Nd100SintranNd500BootHarnessTests) taught us how
//   nd-500-mon drives the ND500 interface. This harness is the octobus
//   equivalent: it captures what SINTRAN actually does when the only ND-500-class
//   processor on the machine is an ND-5000 on the octobus - i.e. whether the
//   XN500/SOCTO octobus path brings the SAMSON CPU up, and where (if anywhere) the
//   handshake stalls. It reuses the proven boot/login/drive plumbing verbatim.
//
//   *** INVESTIGATIVE UNKNOWNS (this is a CAPTURE harness, not a pass/fail gate) ***
//   1. Is THIS SINTRAN L image configured for SAMSON/octobus (5CPUTYPE=3) at all,
//      or only for the ND500 3022? If it only knows the 3022, @nd-500 will find
//      no ND-500 over the octobus - itself a useful finding.
//   2. Does SINTRAN place its 5MPM mailbox header where AttachNd5000Cpu's servicer
//      looks for it (we pass header = MPM window start as a first guess), and is the
//      MPM window really at 0x00420000 on the octobus like it is on the 3022?
//   Soft asserts + always-dump so a stall still yields a full transcript.
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test Emulated.Tests --filter "FullyQualifiedName~Nd100SintranNd5000OctobusBootHarnessTests"
//
// The 75 MB SMD image is NOT a committed asset. It is copied to a WRITABLE temp
// working copy (SINTRAN writes to the pack during boot/login) from the F:\ original
// or a peer session's scratchpad; if neither is found the test is Ignored.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;   // SystemBusAdapter
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;     // Registers, StopMode
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine; // MachineEnvironment
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;  // GenericMachineMemory
using RetroCore.CPU.ND500;   // CpuND500
using RetroCore.CPU.ND500.Servicer; // Nd500MicrocodeServicer (MessageProcessed, MicfuName)
using RetroCore.Buses.NDBus;   // NDBusOctobus
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;               // Numeric, Logger
using RetroCore.Machines.ND100; // ND100Machine, Nd5000CpuAttachment
using NUnit.Framework;
// The microword ND-5000 lives in its own NuGet package namespace; alias it the same way
// OctobusMicrocodeMachineBringupTests does, so ROUND 2 can build the real B30 CPU.
using CpuND5000UC = RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    [NonParallelizable] // boots a full machine on wall-clock-paced RTC; parallel runs starve the timing
    [Explicit("Long-running full-system boot: boots SINTRAN III L and drives the ND-500 monitor over the OCTOBUS (ND-5000)")]
    public class Nd100SintranNd5000OctobusBootHarnessTests
    {
        // Candidate SOURCE locations for the SINTRAN pack (read-only originals). We
        // copy the first that exists to a writable working copy before mounting.
        private static readonly string[] SourceImageCandidates =
        {
            @"F:\ND\SINTRAN-L - 2026\HDD\BIGDISK0-L.IMG",
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Ronny-NDInsight\b2585abf-9e77-4b2e-ba0f-0063296fc872\scratchpad\BIGDISK0-L.IMG",
        };

        // Writable working copy (never the originals - SINTRAN writes to the pack).
        private static readonly string WorkingImagePath =
            Path.Combine(Path.GetTempPath(), "retrocore-nd5000-octobus", "BIGDISK0-L.IMG");

        /// <summary>
        /// Override the source pack with <c>RETROCORE_ND5000_PACK</c> (a full path).
        /// </summary>
        /// <remarks>
        /// WHY: the pack is a variable, not a constant. SINTRAN's ND-500 memory configuration -
        /// including ADRZERO, the ND-100 page that is ND-500 physical address 0 - lives ON the
        /// pack, and the VPARP parameter pointer is computed relative to it (see
        /// docs\CARVE-VPARP-PARAMETER-POINTER-2026-08-27.md in the ND5000UC repo). A run on
        /// BIGDISK0-L.IMG therefore proves nothing about a run on the DOMs pack the operator
        /// actually boots. This lets the same harness be pointed at the failing pack instead of
        /// reasoning about the difference.
        /// </remarks>
        /// <summary>
        /// The monitor command that starts the placed domain: <c>run</c> by default, or the value
        /// of <c>RETROCORE_ND5000_RUN_COMMAND</c>. A program that reads its PARAMETER STRING from
        /// SINTRAN's command buffer (MON 503B NINSTR on device 0 - NC-A06 does, CAT-CAT5 reads the
        /// terminal, device 1) polls an EMPTY buffer forever after a bare <c>run</c>: the
        /// ND-500 Loader Monitor manual (ND-60.136.04A 7.1.4) gives RUN no parameters, while the
        /// domain name typed as a pseudo command (8.1.2 RECOVER-DOMAIN, "the words RECOVER-DOMAIN
        /// can be left out") starts the domain with the rest of the line as its parameters.
        /// corpus703 (2026-09-09): NC-A06 printed its banner and then took 114 x 503B on device 0,
        /// SINTRAN's NINSTR answered "no chars" 56 times, and the compile commands typed at the
        /// terminal were never read. Set e.g. <c>RETROCORE_ND5000_RUN_COMMAND=NC-A06</c> to start
        /// it the way a user does.
        /// </summary>
        private static string RunCommand
        {
            get
            {
                string? v = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RUN_COMMAND");
                return string.IsNullOrWhiteSpace(v) ? "run" : v;
            }
        }

        private static string? PackOverride
        {
            get
            {
                string? v = Environment.GetEnvironmentVariable("RETROCORE_ND5000_PACK");
                return string.IsNullOrWhiteSpace(v) ? null : v;
            }
        }

        /// <summary>
        /// The ND-500 LINKAGE-LOADER distribution floppy, product 210319 (210319H02-XX-01D).
        /// Volume label read with ndtool; carries 8 files under FLOPPY-USER, including the
        /// installer IN-NLL-XX-H02:PROG and a complete runnable LINKAGE-LOAD-H02 domain
        /// (:PSEG/:DSEG/:LINK/:UTIL). Nothing matching 210319 exists anywhere under F:\ND.
        /// See E:\Dev\Ronny\NDInsight\Installation\ND500-PROGRAM-INSTALL-LINKAGE-LOADER-210319.md
        ///
        /// RENAMED 2026-07-30: the media used to be called ND-disk-00042.img and that name no
        /// longer exists on this box. The file is now named after the volume label / product
        /// identifier it actually carries, which is what the install document quotes. Same
        /// 1,310,720-byte image - the file list below was re-verified with ndtool after the
        /// rename.
        /// </summary>
        /// <remarks>
        /// RESOLVED AT RUN TIME (2026-08-27). The hardcoded Downloads path this replaced was
        /// DEAD - the media had been moved to Downloads\OLD - and the failure was silent: the
        /// attach block below printed "NLL floppy NOT FOUND ... not attached" and the run went
        /// on, so a missing fixture and a real emulator defect produced the same transcript.
        /// </remarks>
        private static readonly string? NllFloppyPathOrNull = Nd500TestMedia.NllFloppy;
        private static string NllFloppyPath => NllFloppyPathOrNull ?? "(no NLL floppy image found on this box)";

        // ND-5000 side memory (local bus / segment space for the attached CpuND500).
        // 16 MB mirrors the 3022 harness; generous for CS + swapper. The mailbox and
        // the shared program live in the octobus card's MPM window (below).
        private const uint Nd5000LocalMemBytes = 16u * 1024u * 1024u;

        // 5MPM window on the ND-100 bus. Same base as the ND500 3022 path; 8 MB
        // like NDBusND500IF's default shared-memory size (real swapper needs MB).
        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 8u * 1024u * 1024u;

        private const int BatchCycles = 200_000;
        private const char ESC = (char)0x1B;

        private ND100Machine _machine = null!;
        private NDBusOctobus _octobus = null!;       // the octobus/MPM card (NO 3022)
        private CpuND500 _nd5000cpu = null!;          // the real SAMSON CPU on its own thread
        private Nd5000CpuAttachment _att = null!;

        /// <summary>
        /// ROUND 2 attachment: the microword <c>CpuND5000UC</c> running the real MICRO-5800-B30
        /// control store. Null on the macro round.
        /// </summary>
        private Nd5000MicrocodeCpuAttachment? _hwAtt;

        /// <summary>
        /// ROUND 2: the real 68000 ACCP card running <c>octo.bin</c>. Null on the macro round.
        /// </summary>
        private Nd5000AccpAttachment? _accpAtt;

        /// <summary>
        /// The live attachment whichever round this is, so everything below the attach block works
        /// on both without caring which CPU is underneath.
        /// </summary>
        private INd5000CpuAttachment _live = null!;

        /// <summary>TRUE when RETROCORE_ND5000_FLOPPY mounted a product floppy on FD0 this run,
        /// so the ladder knows to ENTER-DIRECTORY it before place-domain.</summary>
        private bool _floppyAttached;

        /// <summary>The live octobus station, round-agnostic.</summary>
        private OctobusND5000Station? St => _live?.Station;

        /// <summary>
        /// Whichever ND-500/ND-5000 CPU object this round actually attached, as a plain object for
        /// identity reporting.
        /// </summary>
        /// <remarks>
        /// The two rounds attach different CPU TYPES - <c>CpuND500</c> on the functional round,
        /// <c>CpuND5000UC</c> on the microword one - so there is no common typed handle, only a
        /// common identity. This exists because <c>servicerCpu#</c> was computed from
        /// <c>_att?.Cpu</c> alone and therefore printed a flat <c>servicerCpu#0</c> on every
        /// hardware round, which reads exactly like "no CPU is attached to the servicer" and is
        /// not what it means. FIFTH instance of this shape - see the station fix in c77ac8cbc, the
        /// bridge log above, the RAM watch, and the pcb_pia probe. A number is not round-agnostic
        /// just because it prints.
        /// </remarks>
        private object? LiveCpuIdentity => (object?)_att?.Cpu ?? _hwAtt?.Cpu;

        /// <summary>
        /// The MON-call log of whichever process bridge this round actually attached.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this exists</b></para>
        /// The two rounds attach DIFFERENT bridge types - <c>Nd500CpuProcessBridge</c> on the
        /// functional round, <c>Nd5000CpuProcessBridge</c> on the microword one - and the reports
        /// only ever read the first, through <c>_att</c>, which is null by construction on the
        /// hardware round. So the microword lane printed
        /// <c>"bridge MON-call log, UNCONDITIONAL (0)  (NO BRIDGE ATTACHED - that is why this is
        /// empty)"</c> while a bridge WAS attached and logging. The message was not even wrong,
        /// it was answering about the wrong object.
        /// <para>
        /// That matters now because the microword round's remaining defect is the swapper stalling
        /// at START-SWAPPER, and the discriminator is exactly this log: the macro lane's swapper
        /// makes nine monitor calls (<c>micfu[... 24B:9 ...]</c>, <c>swpfu[LNEWSWAP:10 LSWPAGE:1]</c>)
        /// and the microword lane makes ONE (<c>24B:1</c>, <c>LNEWSWAP:1</c>) and stops. Which call,
        /// and what answer it got, cannot be read without this.
        /// </para>
        /// Third instance of the same defect shape tonight - see the station fix in c77ac8cbc.
        /// </remarks>
        private System.Collections.Generic.List<string>? LiveMonCallLog
            => _att?.Bridge?.MonCallLog ?? _hwAtt?.Bridge?.MonCallLog;

        /// <summary>The MON-path report of whichever bridge this round attached.</summary>
        private string LiveMonPathReport()
            => _att?.Bridge != null ? _att.Bridge.MonPathReport()
             : _hwAtt?.Bridge != null ? _hwAtt.Bridge.MonPathReport()
             : "(no ND-5000 bridge attached on either round)";

        /// <summary>
        /// TRUE when this process is running ROUND 2 - the real B30 microcode CPU plus the real
        /// 68000 ACCP firmware - selected by <c>RETROCORE_ND5000_ROUND=hw</c>.
        /// </summary>
        /// <remarks>
        /// <para><b>Ronny's standing rule, 2026-08-29</b></para>
        /// Every measurement round is run TWICE: once on the macro CPU, once on the real microcode
        /// with the real 68k ACCP, to find out what the real hardware does - and the macro side is
        /// then made to match it. Round 2 is the ORACLE; a macro-only conclusion is not a finding.
        /// <para><b>One test, one switch - deliberately</b></para>
        /// Both rounds run the SAME test body with the same instruments. Two separate tests would
        /// drift apart, and a difference between two different tests is not a measurement.
        /// </remarks>
        /// <summary>
        /// Which components of ROUND 2 are real this run: <c>hw</c> = both, <c>hw-cpu</c> = the
        /// microword CPU only, <c>hw-accp</c> = the real 68000 ACCP only; anything else is ROUND 1.
        /// </summary>
        /// <remarks>
        /// <para><b>Why the two halves are separately selectable</b></para>
        /// MEASURED 2026-08-29: attaching BOTH at once killed the ND-100 boot outright - the
        /// console printed nothing at all, not even the SINTRAN banner, and the run failed on the
        /// FIRST assertion, before any octobus behaviour was exercised. With two components swapped
        /// in one step there is nothing to attribute that to. These sub-modes exist so each half
        /// can be ruled in or out on its own: one run each instead of an argument.
        /// </remarks>
        private static string RoundMode =>
            Environment.GetEnvironmentVariable("RETROCORE_ND5000_ROUND") ?? "";

        /// <summary>TRUE when the microword B30 CPU replaces the functional CpuND500 this run.</summary>
        private static bool UseMicrowordCpu => RoundMode == "hw" || RoundMode == "hw-cpu";

        /// <summary>TRUE when the real 68000 ACCP firmware is put on the octobus this run.</summary>
        private static bool UseRealAccp => RoundMode == "hw" || RoundMode == "hw-accp";

        /// <summary>TRUE when anything about this run is not the plain macro round.</summary>
        private static bool HardwareRound => UseMicrowordCpu || UseRealAccp;

        private readonly StringBuilder _console = new StringBuilder();
        private readonly StringBuilder _frames = new StringBuilder(); // DIAGNOSTIC: every inbound octobus frame
        private readonly StringBuilder _servicerMsgs = new StringBuilder(); // DIAGNOSTIC: every mailbox MICFU processed
        private readonly object _consoleLock = new object();
        private int _bootAddress;
        private bool _pumpedOnce;
        private RetroCore.CPU.ND500.SharedMemory.WriteWatchRam _watchRam = null!; // the card's shared memory, see Setup

        private static string? EnsureWorkingCopy()
        {
            string? source = null;
            // An explicit RETROCORE_ND5000_PACK wins over the built-in candidates, so the
            // harness can be aimed at whatever pack is actually failing.
            string? over = PackOverride;
            if (over != null)
            {
                if (!File.Exists(over))
                {
                    TestContext.Out.WriteLine($"RETROCORE_ND5000_PACK is set to '{over}' but that file does not exist.");
                    return null;
                }
                source = over;
                TestContext.Out.WriteLine($"----- pack override: {over} -----");
            }
            for (int i = 0; source == null && i < SourceImageCandidates.Length; i++)
                if (File.Exists(SourceImageCandidates[i])) { source = SourceImageCandidates[i]; break; }
            if (source == null)
                return null;

            Directory.CreateDirectory(Path.GetDirectoryName(WorkingImagePath)!);

            // ALWAYS refresh - every run gets a virgin pack (fix 2026-07-30).
            //
            // This used to copy only when the working file was MISSING or a DIFFERENT SIZE.
            // The pack is a fixed-size disk image, so the size never changes and the copy
            // therefore never happened again after the first run. SINTRAN WRITES to the pack
            // while it boots and while a user is logged in, so the working image accumulated
            // state run over run - and any damage persisted for ever.
            //
            // That is not a theoretical worry: it produced two runs of the SAME code with
            // completely different outcomes (one fully green ladder; the next with
            // nd-500=STALL and a garbage mailbox base of 0x7FFFF6, i.e. the ND-500 monitor
            // never even came up). A harness whose starting state depends on how many times
            // it has been run before cannot be used as evidence about the machine, which is
            // the whole point of this fixture.
            //
            // The copy costs a second or two against a multi-minute boot - a trade worth
            // making unconditionally.
            File.Copy(source, WorkingImagePath, overwrite: true);
            return WorkingImagePath;
        }

        [SetUp]
        public void Setup()
        {
            string? img = EnsureWorkingCopy();
            if (img == null)
                Assert.Ignore("SINTRAN pack BIGDISK0-L.IMG not found in any source location - skipping.");

            RollBreadcrumb();

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // keep the long boot quiet

            // With the ND-5000 run thread ON (see startRunThread below) a microcode runaway can
            // throw on the CPU thread and kill the host before the finally/DumpConsole runs.
            // Capture the cause to a breadcrumb so a crash is still a finding, not a black hole.
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                try
                {
                    string crash = Path.Combine(Path.GetDirectoryName(WorkingImagePath)!, "octobus-runthread-crash.txt");
                    // Report the live CPU on EITHER round: the macro CpuND500 exposes CpuRegisters.PC/
                    // stopMode; the microword CpuND5000UC has no CpuRegisters - its live position is Regs.P
                    // plus the microcode Mpc. Reading _att-only printed "PC=0" on the microword round.
                    string cpuState = _att?.Cpu != null
                        ? $"ND-500 macro PC=0x{(uint)_att.Cpu.CpuRegisters.PC:X8} stopMode={_att.Cpu.StopMode}"
                        : _hwAtt?.Cpu != null
                            ? $"ND-5000 microword P=0x{_hwAtt.Cpu.Regs.P:X8} mpc=0o{System.Convert.ToString(_hwAtt.Cpu.State.Mpc, 8)}"
                            : "ND-5000 (no CPU attached)";
                    File.AppendAllText(crash,
                        $"[UNHANDLED {ex?.GetType().Name}] {ex?.Message}\r\n{ex?.StackTrace}\r\n" +
                        cpuState + "\r\n");
                }
                catch { }
            };

            // ND100CX / MMS2 / FPP48 / 2 MB = the ND100Machine defaults.
            _machine = new ND100Machine(MachineEnvironment.Test);

            // Same device set as the 3022 harness EXCEPT: octobus (ND5000) instead of
            // the 3022 (ND500). No ND500 bus interface anywhere.
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("SMD", 0);   // -> controller bd0 (bus type "BD")
            _machine.CreateAndRegisterDevice("HD", 0);
            _octobus = (NDBusOctobus)_machine.CreateAndRegisterDevice("ND5000", 0); // octobus/MPM card
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("TERM", 7);

            // Attach a REAL ND-5000 (SAMSON) CPU on octobus station 70B, sharing an
            // 8 MB MPM window.
            //
            // startRunThread: TRUE (Ronny decision 2026-07-21: "bring it up to boot swapper").
            // With the run thread ON, AttachNd5000Cpu sets ServiceMailboxOnClock=false and
            // AttachRealCpu wires MailboxDoorbell -> cpu.WakeRunThread + OnRunThreadPark ->
            // DrainDoorbells, and parks the CPU on WAIT at attach; a kick/3START then wakes it
            // so the functional CpuND500 actually EXECUTES over the octobus (instead of the
            // mailbox being answered purely inline by the servicer). KNOWN RISK (documented in
            // the old comment): until the master-clear re-park is solid the run thread can run
            // away to PC=0 and crash the host - the AppDomain UnhandledException guard below
            // preserves a crash breadcrumb so a runaway still yields a finding, not a silent
            // black hole. If it runs away here, that is itself the result: the functional CPU
            // cannot execute the 128-bit CS and Track B (real CpuND5000UC) is required.
            // (old: a bus adapter around the old plain memory class. Here the bus builder makes the same:
            // one bus with this RAM and nothing else on it.)
            var nd5000mem = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, Nd5000LocalMemBytes - 1, "RAM").Build();
            _nd5000cpu = new CpuND500(new Registers(), nd5000mem);

            // The shared memory with the write watch in it, in place before a processor is attached
            // (0x04 = MPM5, as the card itself marks it).
            _watchRam = new RetroCore.CPU.ND500.SharedMemory.WriteWatchRam(MpmStart, MpmSize, "Octobus_SharedRAM") { MemoryType = 0x04 };
            _octobus.DeviceRAM = _watchRam;
            // Opt into the runaway guard: with the run thread ON, a fetch attempted while the
            // program MMU is disabled means the CPU was woken without valid context - trap it
            // (fatal PGF -> stop + report) instead of decoding physical zeros forever.
            _nd5000cpu.TrapUnmappedFetch = true;
            // Keep the tail of the swapper's execution so a stop can be traced back to the
            // instruction that caused it. 256 is plenty to cover a routine and its caller
            // without making the dump unreadable.
            // 256 is the depth this harness is PROVEN stable at. A deeper ring was tried to
            // reach the swapper's startup (the call that hands the globals initialiser its base
            // pointer, 1000103415 from 1000077777 = VA 0x08007FFF) but every attempt aborted the
            // test host. NOT established whether the depth caused that: a second session was
            // running concurrently against the SAME writable pack
            // (the TEMP dir, retrocore-nd5000-octobus/BIGDISK0-L.IMG), which is a far likelier
            // explanation and also aborted a run at depth 256. Re-test deep tracing when the
            // machine is quiet before blaming the ring.
            _nd5000cpu.InstructionTraceDepth = 256;

            // Freeze the ring the moment the swapper's globals initialiser is entered, so it
            // holds the CALLER's argument setup rather than the tail of the run. The
            // initialiser is at 1000103415 octal = VA 0x0800870D (swapper-k01-pseg.asm); it
            // stores its incoming base pointer to 0x2620C, which we measure as ZERO, and every
            // later symptom follows from that. This shows what the caller at 1000077777
            // actually had in hand.
            _nd5000cpu.TraceFreezeAtAddress = 0x0800870D;
            // ND500_TRACE_FREEZE=<hex P> overrides the freeze address (2026-09-10), same knob the
            // direct ND-500 harness has. Used to freeze the macro-round instruction ring at a chosen
            // PC and read the exact retired instructions (op + B/R/W1/W2) there - e.g. rung 18's
            // compare + IF-GO at 0x08001B8D/0x08001B90 that the microword mis-branches.
            {
                string tfOverride = Environment.GetEnvironmentVariable("ND500_TRACE_FREEZE");
                if (!string.IsNullOrWhiteSpace(tfOverride)
                    && uint.TryParse(tfOverride, System.Globalization.NumberStyles.HexNumber, null, out uint tfaOverride))
                {
                    _nd5000cpu.TraceFreezeAtAddress = tfaOverride;
                }
            }
            // ND500_TRACE_DEPTH=<n> sets the macro instruction-ring depth (default 256).
            // ND500_TRACE_KEEPFIRST=1 makes the ring hold the FIRST n retired macro instructions from
            // the swapper's start (clearing TraceFreezeAtAddress) instead of the tail. Together they are
            // the rung-18 FIRST-DIVERGENCE hunt: one macro run dumps the full early macro instruction
            // stream (P/op/B/R/W1/W2) to diff, position-by-position, against the microword's stream
            // (extracted from run703) - the first differing value is the CpuND5000UC semantics bug.
            {
                string tdOverride = Environment.GetEnvironmentVariable("ND500_TRACE_DEPTH");
                if (!string.IsNullOrWhiteSpace(tdOverride)
                    && int.TryParse(tdOverride, out int tdVal) && tdVal > 0)
                {
                    _nd5000cpu.InstructionTraceDepth = tdVal;
                }
                if (Environment.GetEnvironmentVariable("ND500_TRACE_KEEPFIRST") != null)
                {
                    _nd5000cpu.TraceKeepFirst = true;
                    _nd5000cpu.TraceFreezeAtAddress = 0;   // keep the first N from the start, do not freeze early
                }
                // ND500_TRACE_ARM_AT=<hex P> + ND500_TRACE_ARM_NTH=<decimal N> (rung-18 diff harness):
                // hold the ring until PC <ARM_AT> is reached N times, then record from there - so the
                // macro window starts at the SAME iteration as the microword's fn-0xA-60 trace (run703).
                // Combine with KEEPFIRST + a deep DEPTH to keep the whole iteration from its start.
                string armAt = Environment.GetEnvironmentVariable("ND500_TRACE_ARM_AT");
                if (!string.IsNullOrWhiteSpace(armAt)
                    && uint.TryParse(armAt, System.Globalization.NumberStyles.HexNumber, null, out uint armAtVal))
                {
                    _nd5000cpu.TraceArmAtAddress = armAtVal;
                    _nd5000cpu.TraceFreezeAtAddress = 0;   // arm-at replaces the freeze trigger
                    string armNth = Environment.GetEnvironmentVariable("ND500_TRACE_ARM_NTH");
                    if (!string.IsNullOrWhiteSpace(armNth) && int.TryParse(armNth, out int armNthVal) && armNthVal > 0)
                        _nd5000cpu.TraceArmNth = armNthVal;
                }
            }
            // ND500_OPERAND_PROBE=<hex,hex,...> dumps what the CpuND500 DECODER actually built for
            // each listed instruction address (mnemonic, operand mode/base/disp/EA, and implicitly
            // TotalLength via the PC increment) to the ND500_WATCH_LOG file - the authoritative
            // operand decode, not a hand-decode. Same knob the direct ND-500 boot test has. Used to
            // read the STZ operand mode at 0x08001B83 that the microword over-reads by a byte (rung 18).
            {
                string opProbe = Environment.GetEnvironmentVariable("ND500_OPERAND_PROBE");
                if (!string.IsNullOrWhiteSpace(opProbe))
                {
                    var probeList = new System.Collections.Generic.List<uint>();
                    foreach (string tok in opProbe.Split(','))
                        if (uint.TryParse(tok.Trim(), System.Globalization.NumberStyles.HexNumber, null, out uint pa))
                            probeList.Add(pa);
                    if (probeList.Count > 0) _nd5000cpu.OperandProbeAddresses = probeList.ToArray();
                }
            }
            // DIAGNOSTIC KNOB 2026-07-28: the ND-5000 run thread is the ONLY material
            // difference between this harness and the 3022 sibling, whose setup is otherwise
            // identical (same FX/SMD/HD/TERM 5,6,7, same console wiring, same boot path).
            // Since 2026-07-28 every octobus fullflow run stalls at the FIRST ESC -> "ENTER",
            // so the interactive terminal path is dead while the boot itself is healthy.
            // Set RETROCORE_ND5000_RUNTHREAD=0 to attach WITHOUT the run thread and isolate
            // whether that second thread is what kills the console. Default stays TRUE so the
            // normal swapper-execution behaviour is unchanged.
            bool startRunThread = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RUNTHREAD") != "0";
            TestContext.Out.WriteLine($"----- ND-5000 attach: startRunThread={startRunThread} -----");
            _reportClockFaults = true;
            if (UseMicrowordCpu)
            {
                // ROUND 2 - THE ORACLE. Real B30 microcode CPU + real 68000 ACCP firmware.
                //
                // Ronny's standing rule (2026-08-29): find out what the real hardware does, then
                // replicate it in macrocode. Until 2026-08-29 this harness had NEVER attached
                // either real component - it called AttachNd5000Cpu and nothing ever called
                // AttachAccpFirmware - so every octobus conclusion came from hand-written code.
                string csPath = Path.Combine(
                    TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA");
                if (!File.Exists(csPath))
                    Assert.Ignore($"ROUND 2 needs the real control store and it is not there: {csPath}");

                CpuND5000UC mw = new CpuND5000UC();
                mw.Cs.LoadImage(csPath);
                TestContext.Out.WriteLine($"----- ROUND 2: microword B30 CPU, cs={csPath} -----");

                // portBZeroBasedMpm: THE MICROCODE'S ADDRESSES ARE WINDOW OFFSETS, NOT ND-100
                // PHYSICAL ADDRESSES - and this harness is the case the attach helper's own
                // documentation names: "on the booted-SINTRAN path SINTRAN stores 0-based mailbox
                // pointers (the ND-500 'sees MPM from 0'), so the microcode must see MPM from 0
                // too. The bring-up tests keep the default absolute view."
                //
                // MEASURED, run449: with the diagnostics finally connected, `START_MESS` (control
                // store word 0o26) reads 0x8800 - PATCHED by SINTRAN, not the 0x2000 placeholder -
                // and the station derives header 0x00428800 / extBlock 0x00428900, which MATCHES
                // the independently carved `5FPMAILBOX*2048 + cpu*256 + 0x0A` = 0x0042890A. So the
                // mailbox location is agreed and is NOT the defect.
                //
                // But the CPU was attached with the DEFAULT absolute view, so the microcode's idle
                // poll takes START_MESS at face value and reads X5ACT at 0x890A in its own LOCAL
                // memory, while SINTRAN writes the doorbell at 0x0042890A in the MPM. Two
                // different cells, and every other symptom follows: accpCmds=256, accpUnans=0,
                // mprun=True, mpc parked in the idle/SCAN_ACCP anchors, no microcode fault - and
                // msgs=0, micfu[(none)], so the 3RMICV watchdog after STAMIC0 is never answered
                // and SINTRAN reports "Error when loading Control Store" + "ND-500(0) timeout".
                //
                // Env-overridable so the OLD behaviour is still one run away: this is the change
                // that must not be believed on its own reasoning.
                bool zeroBasedMpm = Environment.GetEnvironmentVariable("RETROCORE_ND5000_UZEROMPM") != "0";
                TestContext.Out.WriteLine(
                    $"----- microword MPM view: {(zeroBasedMpm ? "ZERO-BASED (window offsets, booted-SINTRAN)" : "ABSOLUTE (bring-up default)")} -----");
                _hwAtt = _machine.AttachNd5000MicrocodeCpu(
                    _octobus,
                    mw,
                    cpuNumber: 1,
                    mpmStart: MpmStart,
                    mpmSize: MpmSize,
                    startRunThread: startRunThread,
                    portBZeroBasedMpm: zeroBasedMpm);
                _live = _hwAtt;

                // VALUE-TRIGGERED WRITE WATCH on the microword CPU's memory (2026-09-07). The
                // start-swapper failure on this round is the swapper handing SINTRAN 2067B
                // (EILPHSNO, 0x437) in its MON 377B FUNCV argument (measured: bridge MON-call log,
                // call #4 after the explicit 3START has [1]@0x080240B0=0x437). The ND-500 phys
                // watch is a CpuND500 instrument and does not exist here, and the FUNCV cell's
                // physical address is not known up front - so trigger on the VALUE instead: every
                // write of 0x437 (any width) is recorded with the guest P/L/B and the microword
                // Mpc. Bounded to 64 rows. Printed by DumpContextBlockViaWindow.
                if (mw.Memory is MpmBackedMicroMemory mwMem)
                {
                    var cpuRef = mw;
                    // TARGETED CELL WATCH (2026-09-07): the swapper's nine literal $2067 sites are
                    // NEVER reached (run618 P-watch: 0 hits), yet N5STA in the page-in message ends
                    // up 0x437 = 2067B and SINTRAN reports "Illegal physical segment". So 0x437 is
                    // not the EILPHSNO literal - it is READ or COMPUTED. Watch the page-in message's
                    // first two words (LINK+N5STA, ND-500 phys 0x8E30..0x8E37 in the zero-based MPM
                    // view) for EVERY read and write, and the swapper's SWPST cell (swMsg 0x8D30 +
                    // SWPST 0o206 byte = 0x8DB6). Records order, value, guest P/L/B and Mpc, so the
                    // exact write of 0x437 and the reads feeding it are recoverable.
                    // PER-INSTRUCTION P-SPAN WATCH (2026-09-08, after run644). The adapter's P-watch
                    // is a SAMPLER: the station checks P only when a 64-microword tick ends at G,OOPS
                    // (839056 samples per run against hundreds of millions of instructions), so a
                    // 25-instruction worker that runs ~15 times is never sampled - run644: 0 hits on
                    // a full address set. This memory observer fires several times per instruction
                    // and sees the live guest P, so a span test here catches EVERY instruction of
                    // the spans (deduplicated on P). The probe reads guest memory through the same
                    // MpmBackedMicroMemory, which would re-enter this observer - hence the guard.
                    // run646: `Regs.P` read from the observer is STALE too - it is refreshed at tick
                    // boundaries, not per instruction (the only "worker" row was an init-phase
                    // artifact, the "helper" rows were the loop top). What the observer DOES see per
                    // instruction is the instruction FETCH, by physical address. So: map the guard
                    // instructions' virtual addresses to physical once (instruction translation, at
                    // the first SWPSTAT write, when the swapper is mapped) and log every READ that
                    // covers one of them, with the live register file and the guard inputs.
                    uint[] fetchSiteVa =
                    {
                        0x08000C5Cu, // 1000006134 ents           worker entry
                        0x08000C68u, // 1000006150 w1 comp $7     id < 7 ?
                        0x08000C74u, // 1000006164 w1 comp r2     id > bound ?
                        0x08000C78u, // 1000006170 w1 := $2067    EXIT 1
                        0x08000C8Eu, // 1000006216 w test r4      +0o136 != 0 ?
                        0x08000C95u, // 1000006225 w test r4      +0o142 != 0 ?
                        0x08000C99u, // 1000006231 w1 := $2067    EXIT 2
                        0x08000C9Eu, // 1000006236 w4 := r3       slot accepted
                        0x080082A1u, // 1000101241 entd           store-answer helper entry
                        0x080082A7u, // 1000101247 w1 =: SWPSTAT  the status store
                        0x080083D8u, // 1000101730 idx-0 ARM entry (w1 := [0x240BC])  <- run616: the 0x437 store's caller
                        0x080057CBu, // 1000053713 ents           idx-0 worker entry
                        0x080057E7u, // 1000053747 w1 := $2067    idx-0 worker's range-guard exit
                        0x08008360u, // 1000101540 w1 := [DISP]   the dispatcher's index load
                        0x08008366u, // 1000101546 jumpg table+   the dispatch jump
                        // RUNG 3b (run657): the fn-0 pass ends in "Fatal error from Swapper, ERROR CODE
                        // 120B" - the announcer 1000003057 loops on MON 377B [SWPFATAL=0x427, 0o120]. The
                        // error number reaches it through a frame cell from 68 call sites; the constant
                        // 0o120 is stored by `w move $120,b.xx` at nine places. A fetch of the announcer's
                        // `ents` gives L = the caller; a fetch of one of the nine stores names the site.
                        0x0800062Fu, // 1000003057 ents $34        FATAL announcer entry (L = caller, w1 = code)
                        0x0800102Bu, // 1000010053 w move $120,b.124
                        0x08001741u, // 1000013501 w move $120,b.164
                        0x080018F7u, // 1000014367 w move $120,b.240
                        0x08001D14u, // 1000016424 w move $120,b.114
                        0x08002071u, // 1000020161 w move $120,b.130
                        0x08002719u, // 1000023431 w move $120,b.114  (the routine whose MON argc=7 the macro reaches)
                        0x080038E7u, // 1000034347 w move $120,b.64
                        0x08003E10u, // 1000037020 w move $120,b.1070
                        0x080042DEu, // 1000041336 w move $120,b.1704
                        0x08000DA8u, // 1000006650 entry (idx-0 worker's first callee)
                        0x0800544Eu, // 1000052116 entry (idx-0 worker's second callee, page release)
                        0x0800275Cu, // 1000023534 the argc=7 MON call the macro makes after fn 30B
                        // The "segment in use" bit table 0x08023D86 ($1000436606): set in the fn-30B
                        // worker tail through W4, read in the fn-0 pass through W3 - both post-indexed
                        // bit operands. Wrf on these rows gives the state field (w3 at getbf), the
                        // index (w4 at set1, w3 at the load) and the loaded bit (w2 at the test).
                        0x08000D8Cu, // 1000006614 w3 getbf r.4,$32,$4   (state; 0o15/0o16 skip the set)
                        0x08000D9Eu, // 1000006636 bi set1 $1000436606+ (W4)
                        0x08002722u, // 1000023442 bi2 := $1000436606+  (W3)
                        0x0800272Bu, // 1000023453 w test r2 ; zero -> fatal 120B
                    };
                    string[] fetchSiteName =
                    {
                        "WORKER-ENTRY", "CMP-id<7", "CMP-id>bound", "EXIT1-2067", "TEST+0o136", "TEST+0o142", "EXIT2-2067", "SLOT-ACCEPTED", "HELPER-entd", "HELPER-store",
                        "IDX0-ARM", "IDX0-WORKER", "IDX0-EXIT-2067", "DISPATCH-LOAD", "DISPATCH-JUMPG",
                        "FATAL-ANNOUNCER", "E120@1000010053", "E120@1000013501", "E120@1000014367", "E120@1000016424", "E120@1000020161",
                        "E120@1000023431", "E120@1000034347", "E120@1000037020", "E120@1000041336", "CALLEE-1000006650", "CALLEE-1000052116", "MON7@1000023534",
                        "INUSE-getbf-state", "INUSE-set1(W4)", "INUSE-load(W3)", "INUSE-test(w2)",
                    };
                    uint[] fetchSitePa = new uint[fetchSiteVa.Length];
                    bool fetchSitesMapped = false;
                    bool spanProbeBusy = false;
                    // Re-mapped at EVERY SWPSTAT write (run649: 0 fetch hits with a mapping taken
                    // once at init, Mpc=0o220). The mapping is per DOMAIN/PCB, and the process that
                    // runs the swapper after the explicit 3START need not be the one that ran its
                    // init - so translate again each time the bridge parks/answers, and log the
                    // mapping only when it changes.
                    void MapFetchSites()
                    {
                        if (spanProbeBusy) return;
                        spanProbeBusy = true;
                        try
                        {
                            bool all = true, changed = false;
                            var sbm = new StringBuilder($"  FETCH-SITES mapped (Mpc=0o{Convert.ToString(cpuRef.State.Mpc, 8)}):");
                            for (int i = 0; i < fetchSiteVa.Length; i++)
                            {
                                uint pa;
                                if (!cpuRef.TryTranslateForInspection(fetchSiteVa[i], isInstruction: true, out pa)) { all = false; pa = 0xFFFFFFFFu; }
                                if (fetchSitePa[i] != pa) changed = true;
                                fetchSitePa[i] = pa;
                                sbm.Append($" {fetchSiteName[i]}@0x{fetchSiteVa[i]:X8}->0x{pa:X6}");
                            }
                            fetchSitesMapped = all;
                            if (changed) lock (_uwPcWatch) _uwPcWatch.Add(sbm.ToString());
                        }
                        finally { spanProbeBusy = false; }
                    }
                    void FetchWatch(string kind, uint nd500, int width)
                    {
                        if (spanProbeBusy || !fetchSitesMapped || kind != "RD" || _uwPcWatch.Count >= 200) return;
                        int site = -1;
                        for (int i = 0; i < fetchSitePa.Length; i++)
                        {
                            uint pa = fetchSitePa[i];
                            if (nd500 <= pa && pa < nd500 + (uint)width) { site = i; break; }
                        }
                        if (site < 0) return;
                        spanProbeBusy = true;
                        try
                        {
                            var r = cpuRef.Regs;
                            var sb = new StringBuilder();
                            sb.Append(site >= 8 ? "  STORE-ANSWER " : "  FN30B-WORKER ").Append(fetchSiteName[site]);
                            sb.Append($" fetch=0x{nd500:X6}/{width} P=0x{r.P:X8} L=0x{r.L:X8} B=0x{r.B:X8} R=0x{r.R:X8} Mpc=0o{Convert.ToString(cpuRef.State.Mpc, 8)} Wrf=[");
                            for (int i = 0; i < r.Wrf.Length; i++)
                                sb.Append(i == 0 ? "" : " ").Append($"{r.Wrf[i]:X8}");
                            sb.Append(']');
                            string Hw(uint va)
                            {
                                uint pa;
                                if (!cpuRef.TryTranslateForInspection(va, isInstruction: false, out pa)) return "(untr)";
                                return $"0x{cpuRef.Memory.Read(pa, 2):X4}";
                            }
                            string W(uint va)
                            {
                                uint pa;
                                if (!cpuRef.TryTranslateForInspection(va, isInstruction: false, out pa)) return "(untr)";
                                return $"0x{cpuRef.Memory.Read(pa, 4):X8}";
                            }
                            // The guard's inputs: id = hw[R+0o20]; bound = hw[0x08012854]; b.40 = the
                            // worker's own copy of the id; entry = id*0o144 + 0x08038000, +0o136/+0o142.
                            string idStr = Hw(r.R + 0x10u);
                            uint id = 0;
                            bool idOk = idStr.StartsWith("0x") && uint.TryParse(idStr.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out id);
                            sb.Append($" | id[R+0o20]={idStr} bound.hw[0x08012854]={Hw(0x08012854u)} b.40={W(r.B + 0x20u)}");
                            if (idOk)
                            {
                                uint entry = 0x08038000u + id * 100u;
                                sb.Append($" entry=0x{entry:X8} +0o136={Hw(entry + 0x5Eu)} +0o142={Hw(entry + 0x62u)}");
                            }
                            lock (_uwPcWatch) _uwPcWatch.Add(sb.ToString());
                        }
                        catch (Exception ex) { lock (_uwPcWatch) _uwPcWatch.Add($"  FETCH-WATCH probe failed at 0x{nd500:X6}: {ex.Message}"); }
                        finally { spanProbeBusy = false; }
                    }
                    void Rec(string kind, uint nd500, uint ram, int width, uint value)
                    {
                        if (spanProbeBusy) return;   // our own probe reads - not guest traffic
                        FetchWatch(kind, nd500, width);
                        bool inN5sta = nd500 >= 0x8E30 && nd500 < 0x8E38;
                        bool inSwpst = nd500 >= 0x8DB4 && nd500 < 0x8DB8;
                        bool is437 = value == 0x437u;
                        // CONTEXT BLOCK P/L (2026-09-08): the swapper's block at CTXBASE+0x100 =
                        // 0x2A100. SINTRAN writes the ENTRY P (0x08000004) there before each 3START
                        // (run629 macro fingerprint). If the microcode's IDLE CNTXTSAVE (0o24725 ->
                        // 0o14666) writes the PARKED P (0x08008255) over it because SRF11 still says
                        // "process loaded", that write shows here with its Mpc.
                        bool inCtxP = nd500 >= 0x2A100 && nd500 < 0x2A108;
                        // RUNG 2 (2026-09-08): fn 5's swap-in worker (1000077534 = 0x08007F5C..) walks
                        // a descriptor block whose bound `[block+2]` arrived as 0x0FFF on this round
                        // (run624 trace). Catch every halfword READ of 0x0FFF while P is in that
                        // worker, with its ND-500 address, so the block that supplies it is named.
                        // run638: ZERO rows with the P window 0x08007F5C.. - the `h1 := r.2` that
                        // loads the bound is at 1000072507 = 0x08007547, BELOW that window (the
                        // 0o72xxx descriptor loop is not fn 5's worker body). Drop the P gate: log
                        // every halfword READ of 0x0FFF and every halfword WRITE of 0x0FFF (the
                        // origin), each with its ND-500 address, P and Mpc.
                        bool boundRead = width == 2 && value == 0x0FFFu;
                        // run639: the first 0x0FFF is a WRITE at P=0x08007479 (1000072165 `h1 =: r.2`
                        // after `h1 := r.2; h1 - $1`): pair entry 0's count was 0x1000 before the
                        // decrement. That entry is the FRAME-LOCAL pair table at b.70 (B+0x38 =
                        // phys 0x4DB98, 28 x 4 bytes), initialised from D-space 0x08024038 (zeros in
                        // the DSEG image, no swapper writer) and then filled from the record's pairs.
                        // Catch every WRITE into the table (the init and the fill, with P) and every
                        // access to the init constant's cell (a runtime clobber would show here).
                        bool pairTbl = kind == "WR" && nd500 >= 0x4DB98 && nd500 < 0x4DC08;
                        bool initConst = nd500 >= 0x4D838 && nd500 < 0x4D83C;
                        // The swapper's outgoing status cell SWPSTAT = D-space 0x080240B0 = phys
                        // 0x4D8B0 [same mapping]. Every WRITE to it, with value and P: on the
                        // microword round it receives 0x437 from the store-answer helper.
                        bool swpstatWr = kind == "WR" && nd500 >= 0x4D8B0 && nd500 < 0x4D8B4;
                        if (swpstatWr) MapFetchSites();   // the swapper is mapped by now - resolve the fetch sites once
                        // DISPATCH WATCH (2026-09-08, after run616's L was finally read): the 0x437
                        // status is stored by the store-answer helper CALLED FROM THE idx-0 ARM
                        // (L=0x080083F2 = 1000101762), not from fn 30B's arm. The dispatcher indexes
                        // its jump table (D-space 0x08026198, 29 entries) with the fn code it copied
                        // from FN [0x080240B0] into DISP [0x080240B8] right after the MON returns
                        // (1000101171/1000101177), then zeroes FN. So: every READ and WRITE of the FN
                        // cell and the DISP cell, and every READ of the jump table, in stream order
                        // with the bridge's own write-back rows (Mpc=0o647 = parked). The init-time
                        // rows (pair table, init constant, 0x0FFF reads, 0x437 memsets) are dropped -
                        // they filled the 600-row cap before the first fn 30B in run643-649.
                        bool fnCell = nd500 >= 0x4D8B0 && nd500 < 0x4D8B4;                       // FN / SWPSTAT
                        // FN-VALUE TRACE ARM (2026-09-09, rung 12): start the microword state trace the
                        // moment the FN cell receives the requested function code (MSG_CONMC's write-back,
                        // Mpc 0o15747), so the trace is that job's execution from its first instruction.
                        // RETROCORE_ND5000_UWTRACE_FN_NTH (decimal, default 1) picks WHICH write of that
                        // value arms it: run680 armed on the first 0x18 and traced the declare of
                        // segment 0xA, not 0xB - the 0xB declare is a later 0x18 write-back.
                        if (_uwTrace == null && !_uwTraceDone && UwTraceFn != 0xFFFFFFFFu
                            && fnCell && kind == "WR" && value == UwTraceFn && ++_uwTraceFnSeen >= UwTraceFnNth)
                        {
                            _uwTrace = RetroCore.CPU.Microcode.ND5000UC.MicroStateTrace.ToFile(
                                System.IO.Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? ".", "run-uwtrace-descriptor.log"),
                                @"E:\Dev\Ronny\ND5000UC\docs\MC\MICRO-5800-B30.LABE");
                            mw.StateTrace = _uwTrace;
                        }
                        // SINTRAN'S ANSWER, AS THE MICROCODE READS IT (2026-09-09, rung 12). On the macro
                        // round the montrail prints every 3MONCO's RAW kflip/mask/FUNCV and SWPFU/SWPST/
                        // HSWPI; on this round the restart is MSG_CONMC's own and nothing printed them, so
                        // the two rounds' answer sequences (which diverge at the swapper's 3rd stop,
                        // run678 vs run680) could not be compared field by field. At the write-back word
                        // (MSG_CONMC_4+8, 0o15747) dump the swapper message's answer fields: halfwords
                        // 0o11 KFLIP, 0o12 NUMPA(mask), 0o13-14 FUNCV, and parameter words 1-3 at 0o100
                        // (5AP1/5DP1 = SWPFU), 0o102 (5AP2/5DP2 = SWPST), 0o104 (HSWPI).
                        if (fnCell && kind == "WR" && cpuRef.State.Mpc == 0x1BE7 /* 0o15747 */ && _uwValueWatch.Count < UwValueWatchCap)
                        {
                            const uint SwMsg = 0x00428D30u;   // the swapper's message (machine byte address)
                            // Raw PHYSICAL halfword by machine byte address (the 5MPM window is physical
                            // memory - same accessor as the SWMSG probe's RawW).
                            ushort RawW(uint byteAddr) { try { return _machine.mem.ReadMemory32W(byteAddr, false); } catch { return 0xDEAD; } }
                            string answerRow = $"  3MONCO@0x{SwMsg:X8} FN:=0x{value:X8}"
                                + $" | kflip@0o11=0x{RawW(SwMsg + 0x12):X4} mask@0o12=0x{RawW(SwMsg + 0x14):X4}"
                                + $" funcv@0o13-14=0x{RawW(SwMsg + 0x16):X4}{RawW(SwMsg + 0x18):X4}"
                                + $" | p1@0o100=0x{RawW(SwMsg + 0x80):X4}{RawW(SwMsg + 0x82):X4}(lo=SWPFU)"
                                + $" p2@0o102=0x{RawW(SwMsg + 0x84):X4}{RawW(SwMsg + 0x86):X4}(lo=SWPST)"
                                + $" p3@0o104=0x{RawW(SwMsg + 0x88):X4}{RawW(SwMsg + 0x8A):X4}(HSWPI)"
                                + $" | P=0x{cpuRef.Regs.P:X8}";
                            lock (_uwValueWatch) _uwValueWatch.Add(answerRow);
                            // RUNG 12 (2026-09-09): descriptors 10..12 as the swapper will see them
                            // for THIS job, read through CpuND5000UC's own translation (the table lies
                            // beyond the DSEG image, lesson #48). The macro bridge prints the same
                            // rows at its RESTART write-back, so the two rounds compare column for
                            // column. Capped: the `run` step repeats FN := 0xA on every page-in.
                            if (_uwDescriptorDumpsLeft > 0 && (value == 0x18 || value == 0x0A || value == 0x00 || value == 0x09))
                            {
                                _uwDescriptorDumpsLeft--;
                                ushort? ReadHalfword(uint logical)
                                {
                                    if (!cpuRef.TryTranslateForInspection(logical, isInstruction: false, out uint pa)) return null;
                                    try { return _machine.mem.ReadMemory32W(0x420000u + pa, false); } catch { return null; }
                                }
                                string dump = $"  DESCRIPTORS at FN:=0x{value:X2} (microword, through CpuND5000UC translation):\n"
                                    + RetroCore.CPU.ND500.Servicer.SwapperDescriptorDump.Format(ReadHalfword, 10, 3, "    ");
                                lock (_uwValueWatch) _uwValueWatch.Add(dump);
                            }
                        }
                        bool dispCell = nd500 >= 0x4D8B8 && nd500 < 0x4D8BC;                     // DISP (dispatch index)
                        bool jumpTbl = kind == "RD" && nd500 >= 0x4F998 && nd500 < 0x4FA0C;      // jumpg table 0x08026198+
                        bool store437 = kind == "WR" && is437 && nd500 != 0;
                        if (!inN5sta && !inSwpst && !inCtxP && !fnCell && !dispCell && !jumpTbl && !store437) return;
                        if (_uwValueWatch.Count >= UwValueWatchCap) return;
                        lock (_uwValueWatch)
                            _uwValueWatch.Add(
                                $"  {kind} nd500=0x{nd500:X8} w={width} val=0x{value:X8}"
                                + $"{(inN5sta ? " [N5STA]" : inSwpst ? " [SWPST]" : inCtxP ? " [CTXBLK-P/L]" : fnCell ? (kind == "WR" ? " [FN-WR]" : " [FN-RD]") : dispCell ? (kind == "WR" ? " [DISP-WR]" : " [DISP-RD]") : jumpTbl ? $" [JUMPTBL-RD idx={(nd500 - 0x4F998) / 4}]" : store437 ? " [STORE-437]" : "")}"
                                + $" P=0x{cpuRef.Regs.P:X8} L=0x{cpuRef.Regs.L:X8} B=0x{cpuRef.Regs.B:X8}"
                                + $" Mpc=0o{Convert.ToString(cpuRef.State.Mpc, 8)}");
                    }
                    // TRACE TRIGGER (2026-09-08): the FAILING descriptor pass is the one where the
                    // swapper reads a message with N5STA=6 (run619: N5STA=6 reads immediately precede
                    // the 0x437 writes; the working passes read N5STA=3). Arm the microword state
                    // trace on the FIRST N5STA=6 read so it captures the failing computation, not the
                    // earlier working ones. Enable/disable happen on this tick thread, same as Tick().
                    // TWO-STAGE (2026-09-08). Stage 1: the N5STA=6 read marks "the failing
                    // message is being processed". Stage 2 (in the P-watch below): the first entry
                    // into the descriptor loop AFTER stage 1 enables the trace. run623 armed on
                    // stage 1 alone and spent its 40k lines on the swapper's init memset
                    // (SFILLWF) - the loop was still far ahead. Capped at 30k lines: one loop
                    // iteration is ~150 microwords, so that is ~200 iterations, enough to see
                    // h1 := r.2 / h4 := b.360 extend and the comp2 + if <<= decide.
                    void MaybeArmTrace(uint nd500, uint value)
                    {
                        if (_uwTraceDone) return;
                        // RE-TARGETED (2026-09-08, after run631): arm on the C# stand-in's own
                        // fingerprint read of the context block P (nd500 0x2A100 read while the CPU
                        // is parked at Mpc=0o647) - that IS the explicit 3START instant. The trace
                        // then covers unpark -> IDLE -> ACTIVATE -> 0o24724/25 (SRF11 test) ->
                        // CNTXTSAVE (0o14666+) with the SRF 0o2000-0o2077 block diffed, so it shows
                        // whether SRF11 (0o2013) is rewritten before the test or the save comes
                        // from another call site, and where the microcode goes after the save.
                        // The boot start is served natively by the microcode (CNTXTLOAD reads at
                        // Mpc 0o14751, never a parked 0o647 read - run630), so the FIRST read at
                        // Mpc 0o647 is the explicit START-SWAPPER's stand-in fingerprint.
                        // RE-TARGETABLE (2026-09-08, after run660): RETROCORE_ND5000_UWTRACE_CTX names
                        // the context block whose stand-in read arms the trace. Default 0x2A100 = the
                        // swapper's (process 0) explicit START-SWAPPER. 0x2A200 = process 1's block,
                        // i.e. the 3START that `run` sends for the user program: run660 showed the
                        // microword CPU taking that 3START and then sitting in the IDLE loop
                        // (Mpc 0o24712) with no page-fault message ever posted, while the macro
                        // control page-faults at 0x08000004 at once (TRAP 46B, psn 11) and hands the
                        // swapper fn 0xA. The trace from that instant shows where the microcode goes.
                        // RE-KEYED (2026-09-09, rung 10): nothing parks any more - the seam hands the
                        // MON exit to the microcode and the walk leaves every 3START to the IDLE poll -
                        // so there is no read at 0o647. The one read that always marks "this block is
                        // being loaded" is CNTXTLOAD's own P read at Mpc 0o14751 (0x19E9), on every
                        // round: arm on the FIRST such read of the named block.
                        if (_uwTrace == null && nd500 == UwTraceCtx
                            && (cpuRef.State.Mpc == 0x1A7 /* 0o647, the old park */ || cpuRef.State.Mpc == 0x19E9 /* 0o14751 CNTXTLOAD */))
                        {
                            _uwCtxReadsAtPark++;
                            if (_uwCtxReadsAtPark >= 1)
                            {
                                _uwTrace = RetroCore.CPU.Microcode.ND5000UC.MicroStateTrace.ToFile(
                                    System.IO.Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? ".", "run-uwtrace-descriptor.log"),
                                    @"E:\Dev\Ronny\ND5000UC\docs\MC\MICRO-5800-B30.LABE");
                                mw.StateTrace = _uwTrace;
                            }
                        }
                        if (_uwTrace != null && _uwTrace.Lines > UwTraceLines)
                        {
                            mw.StateTrace = null;
                            _uwTrace.Flush();
                            _uwTrace.Dispose();
                            _uwTrace = null;
                            _uwTraceDone = true;
                        }
                    }
                    mwMem.WriteObserver = (byteAddress, ramAddr, width, value) => { Rec("WR", byteAddress, ramAddr, width, value); MaybeArmTrace(byteAddress, value); };
                    mwMem.ReadObserver = (byteAddress, ramAddr, width, value) => { Rec("RD", byteAddress, ramAddr, width, value); MaybeArmTrace(byteAddress, value); };
                }
                // ND-500 P-WATCH on the swapper's nine "w1 := $2067" EILPHSNO sites (2026-09-07).
                // The swapper runs on THIS CPU (segment-1 virtual = 0x08000000 + byte offset), so
                // its own reject sites are the thing to watch - not S3SM5 on the ND-100. Addresses
                // are the octal byte offsets from swapper-k01-pseg.asm + 0x08000000. When one
                // fires we record P/L/B/R and the whole W register file, so the comparison the
                // swapper just failed (the value in w1 before it loaded $2067) is captured.
                var cpuForWatch = mw;
                var adapter = _hwAtt?.Adapter;
                if (adapter != null)
                {
                    uint[] sites =
                    {
                        0x08000C78, // 1000006170  range test (handoff: eliminated)
                        0x08000C99, // 1000006231  validates table entry +0o136/+0o142
                        0x08003A43, // 1000035103
                        0x080044BD, // 1000042275
                        0x08005469, // 1000052151
                        0x080057E7, // 1000053747
                        0x0800697E, // 1000064576
                        0x08006A08, // 1000065010
                        0x08006A35, // 1000065065
                    };
                    // TRIGGER for the gated microword state trace (2026-09-08): the swapper builds
                    // the page-in descriptor that comes out 0x437 in the byte-pointer/bit-field code
                    // at ND-500 0o72520-72640 (LADDR $6000000000 + PUTBF + CLEBI). Enable the
                    // MicroStateTrace when P first reaches the routine entry 0x08007550 (0o72520) so
                    // the exact divergent microword and its register flow are captured, then cap it.
                    // RANGE watch over the descriptor builder 0o72520-72640 = 0x08007550..0x080075A0.
                    // Exact-address matching missed (run620: 0 hits) because P at the G,OOPS boundary
                    // is the NEXT instruction; a range catches the region however P lands.
                    // RE-TARGETED AGAIN (2026-09-08, after run642/643). Two address conversions
                    // above were wrong: the fn-30B worker's id bound is `$1000224124` = octal
                    // offset 0o224124 = 0x12854 -> 0x08012854 (a HALFWORD, `h wconv`), not
                    // 0x08022124; and the store-answer helper is 1000101241 = 0o101241 = 0x080082A1,
                    // one byte ABOVE the range watched in run643. The worker (1000006134..1000006235
                    // = 0x08000C5C..0x08000C9D) has exactly two `w1 := $2067; retk` exits:
                    //   0o6170 (0x08000C78): id < 7 or id > hw[0x08012854]  (id = message hw at R+0o20)
                    //   0o6231 (0x08000C99): table-A entry (id*0o144 + 0x08038000) has +0o136 != 0
                    //                         or +0o142 != 0 (segment slot already in use)
                    // P at the G,OOPS boundary is the NEXT instruction, so an exact-address set only
                    // catches a site when a boundary lands exactly on it. Put EVERY address of both
                    // spans in the set: any boundary inside them hits, and the row logs the guard's
                    // real inputs read live.
                    var siteSet = new HashSet<uint>(sites);
                    for (uint a = 0x08000C5Cu; a <= 0x08000CA4u; a++) siteSet.Add(a);   // fn-30B worker
                    for (uint a = 0x080082A1u; a <= 0x080082B1u; a++) siteSet.Add(a);   // store-answer helper
                    adapter.MacroPcWatch = siteSet;
                    // RE-TARGETED (2026-09-08, after run640): the descriptor loop and its 0x0FFF
                    // bound are IDENTICAL on the macro round (entry 0 = {7, 0x1000} filled at
                    // P=0x08007456, decremented at 0x08007479 on both) - it initialises all 4096
                    // page descriptors, legitimately. What differs is the STATUS the swapper hands
                    // back: 0x437 through the store-answer helper at 1000101241 (P=0x08008291..).
                    // Watch that helper's entry and log its first hits with L (= the calling fn
                    // dispatch arm) and the whole W register file (w1 = the status being stored).
                    // Corrected after run643: the helper is 0o101241 = 0x080082A1 (see the site-set
                    // comment above); the previous range 0x08008291..0x080082A0 ended one byte short.
                    adapter.MacroPcRangeLo = 0x080082A1;
                    adapter.MacroPcRangeHi = 0x080082B2;
                    // RIOM SOURCE-ADDRESS LOG (2026-09-08). The loop trace (run624) shows the page
                    // count the swapper loops on is 0x0FFF = 4095, loaded correctly (zero-filled)
                    // from the {start page, count} pair the RIOM at 1000101356 (0x080082EE) copied
                    // in from the SWMSG. So the VALUE is wrong, not the load. The CPU's own
                    // DataResolveLog records every data-address resolution while P is in a range;
                    // arm it over the RIOM so its source (the SWPINFO cell, a window BYTE offset on
                    // this lane) -> physical mapping is printed, not assumed.
                    mw.DataResolveLo = 0x080082E0;
                    mw.DataResolveHi = 0x08008300;
                    // RETROCORE_ND5000_RESOLVELOG=<loHex>:<hiHex>[:phys] overrides the window; ":phys"
                    // keeps only RD,PHYS/WR,PHYS resolutions (the MM,PHS path) - rung 14 (2026-09-09):
                    // SINTRAN's 31B PHYSWR of process 1's segment-0 capability (PHS 10, offset 0x40)
                    // ran natively and the bytes never reached DIT+0x40; this prints where they went.
                    string? resolveSpec = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RESOLVELOG");
                    if (!string.IsNullOrEmpty(resolveSpec))
                    {
                        string[] parts = resolveSpec.Split(':');
                        if (parts.Length >= 2)
                        {
                            mw.DataResolveLo = Convert.ToUInt32(parts[0], 16);
                            mw.DataResolveHi = Convert.ToUInt32(parts[1], 16);
                            mw.DataResolvePhysOnly = parts.Length >= 3 && parts[2] == "phys";
                            // Optional 4th field = row cap (decimal). run692's 600 rows ran out in the
                            // swapper's DIT build (256 reads at P=0x0800115C) before SINTRAN's 2-byte
                            // capability write came.
                            mw.DataResolveLogCap = parts.Length >= 4 ? int.Parse(parts[3]) : 600;
                        }
                    }
                    adapter.MacroPcWatchHit = p =>
                    {
                        // Stage 2 of the trace trigger: first loop-region entry AFTER the N5STA=6
                        // read (stage 1) enables the microword state trace. Region entries before
                        // stage 1 are the working passes and are ignored.
                        if (_uwPcWatch.Count >= 96) return;
                        bool inHelper = p >= 0x080082A1u && p <= 0x080082B1u;
                        bool inWorker = p >= 0x08000C5Cu && p <= 0x08000CA4u;
                        var r = cpuForWatch.Regs;
                        var sb = new StringBuilder();
                        sb.Append(inHelper ? "  STORE-ANSWER" : inWorker ? "  FN30B-WORKER" : "  EILPHSNO-site");
                        sb.Append($" P=0x{p:X8} L=0x{r.L:X8} B=0x{r.B:X8} R=0x{r.R:X8} Wrf=[");
                        for (int i = 0; i < r.Wrf.Length; i++)
                            sb.Append(i == 0 ? "" : " ").Append($"{r.Wrf[i]:X8}");
                        sb.Append(']');
                        // The fn-30B worker's guard inputs, read LIVE through the process mapping:
                        //   id      = halfword at R+0o20 (the message's segment number)
                        //   bound   = halfword at 0x08012854 (`h wconv $1000224124`)
                        //   entry   = id*0o144 + 0x08038000; +0o136 and +0o142 must both be 0
                        if (inWorker || inHelper)
                        {
                            try
                            {
                                string Hw(uint va)
                                {
                                    uint pa;
                                    if (!cpuForWatch.TryTranslateForInspection(va, isInstruction: false, out pa)) return "(untr)";
                                    return $"0x{cpuForWatch.Memory.Read(pa, 2):X4}";
                                }
                                string W(uint va)
                                {
                                    uint pa;
                                    if (!cpuForWatch.TryTranslateForInspection(va, isInstruction: false, out pa)) return "(untr)";
                                    return $"0x{cpuForWatch.Memory.Read(pa, 4):X8}";
                                }
                                uint idVa = r.R + 0x10u;
                                string idStr = Hw(idVa);
                                uint id = 0;
                                bool idOk = idStr.StartsWith("0x") && uint.TryParse(idStr.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out id);
                                uint entry = 0x08038000u + id * 100u;
                                sb.Append($" | id[R+0o20]={idStr} bound.hw[0x08012854]={Hw(0x08012854u)} b.40={W(r.B + 0x20u)}");
                                if (idOk)
                                    sb.Append($" entry=0x{entry:X8} +0o136={Hw(entry + 0x5Eu)} +0o142={Hw(entry + 0x62u)}");
                            }
                            catch (Exception ex) { sb.Append($" (guard-input read failed: {ex.Message})"); }
                        }
                        lock (_uwPcWatch) _uwPcWatch.Add(sb.ToString());
                    };

                    // RETROCORE_ND5000_UWWATCH=chain (2026-09-27, for nd500uc-11's cross-check of their
                    // T2.2a / B32 fault): REPLACES the EILPHSNO set above with a watch on NC-A06's
                    // linked-chain walker 0x08025195 (`ents $0x3C; w1 := $0x801ADEC; w1 =: b.0xC;
                    // w test b.0x18 ...`) and its caller 0x08024DCB (`w1 := @b.0x18; call $0x8025195,
                    // $0x2,b.0x44,r1.(0x0)`). Per row: P, L, B, b.0x14, b.0x18 and the words at
                    // [b.0x18], +2 and +6 - the deciding field. On the functional lane [b.0x18] is a
                    // segment-2 pointer (0x1000xxxx); on the 3022 microword lane it is 0x00xx1000, a
                    // halfword counter joined to half a pointer, and every record in that chain faults.
                    // Whether the ND-5000 microword lane prints the first shape or the second says
                    // whether the head-selection defect is shared by both microword engines.
                    //
                    // Reads go through TryTranslateForInspection (no faults raised). Rows carry B and L
                    // so a hit from another process sharing the same P range (the swapper lives at
                    // 0x0800xxxx too) is visible as an implausible B - their trap 1. The row count and
                    // the boundaries-seen counter are printed at the end so a capped or never-armed
                    // capture announces itself - their trap 3.
                    if (Environment.GetEnvironmentVariable("RETROCORE_ND5000_UWWATCH") == "chain")
                    {
                        adapter.MacroPcWatch = null;
                        adapter.MacroPcRangeLo = 0x08025195;
                        adapter.MacroPcRangeHi = 0x080251C0;
                        var callerSet = new HashSet<uint>();
                        for (uint a = 0x08024DC1u; a <= 0x08024DDAu; a++) callerSet.Add(a);
                        adapter.MacroPcWatch = callerSet;
                        TestContext.Out.WriteLine("----- UW WATCH: chain walker 0x08025195..0x080251BF + caller 0x08024DC1..0x08024DDA (RETROCORE_ND5000_UWWATCH=chain) -----");
                        adapter.MacroPcWatchHit = p =>
                        {
                            if (_uwPcWatch.Count >= 400) return;
                            var r = cpuForWatch.Regs;
                            var sb = new StringBuilder();
                            bool inCaller = p >= 0x08024DC1u && p <= 0x08024DDAu;
                            sb.Append(inCaller ? "  CHAIN-CALLER" : "  CHAIN-WALKER");
                            sb.Append($" P=0x{p:X8} L=0x{r.L:X8} B=0x{r.B:X8}");
                            string W(uint va)
                            {
                                uint pa;
                                if (!cpuForWatch.TryTranslateForInspection(va, isInstruction: false, out pa)) return "(untr)";
                                return $"0x{cpuForWatch.Memory.Read(pa, 4):X8}";
                            }
                            string Hw(uint va)
                            {
                                uint pa;
                                if (!cpuForWatch.TryTranslateForInspection(va, isInstruction: false, out pa)) return "(untr)";
                                return $"0x{cpuForWatch.Memory.Read(pa, 2):X4}";
                            }
                            try
                            {
                                string b14 = W(r.B + 0x14u);
                                string b18 = W(r.B + 0x18u);
                                sb.Append($" b.0x14={b14} b.0x18={b18}");
                                uint head;
                                if (b18.StartsWith("0x") && uint.TryParse(b18.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out head) && head != 0)
                                    sb.Append($" [b.0x18]={W(head)} +2={W(head + 2u)} +6={W(head + 6u)} hw+0={Hw(head)}");
                            }
                            catch (Exception ex) { sb.Append($" (read failed: {ex.Message})"); }
                            lock (_uwPcWatch) _uwPcWatch.Add(sb.ToString());
                        };
                    }

                    // RETROCORE_ND5000_UWWATCH=range:<loHex>:<hiHex>[:<cap>[:<bLoHex>:<bHiHex>]]
                    // (2026-09-27, B31): a plain macro-instruction-boundary trace of the microword CPU
                    // over ONE P range - every boundary inside it logs P, L, B, R and the W file.
                    // Nothing is interpreted. It exists because the microword lane has no ITRACE ring:
                    // after CPU-STAT's `d4 + $1.0` at 0x0800411B started decoding (387902d30) the run
                    // ends in SINTRAN's "Illegal physical segment" within 8 s and no instrument said
                    // which instruction CPU-STAT reached last. Reads nothing from memory, so it cannot
                    // fault the process.
                    // The optional B window is the process filter: the swapper ALSO runs at
                    // 0x0800xxxx (its B is 0x0802xxxx) and the first run without the filter spent the
                    // whole cap on swapper rows during place-domain. CPU-STAT's data segment is
                    // segment 0, so its B is below 0x08000000.
                    string? uwRange = Environment.GetEnvironmentVariable("RETROCORE_ND5000_UWWATCH");
                    if (uwRange != null && uwRange.StartsWith("range:", StringComparison.Ordinal))
                    {
                        string[] parts = uwRange.Substring(6).Split(':');
                        if (parts.Length >= 2)
                        {
                            uint lo = Convert.ToUInt32(parts[0], 16);
                            uint hi = Convert.ToUInt32(parts[1], 16);
                            int cap = parts.Length >= 3 ? int.Parse(parts[2]) : 400;
                            uint bLo = parts.Length >= 5 ? Convert.ToUInt32(parts[3], 16) : 0u;
                            uint bHi = parts.Length >= 5 ? Convert.ToUInt32(parts[4], 16) : uint.MaxValue;
                            adapter.MacroPcWatch = null;
                            adapter.MacroPcRangeLo = lo;
                            adapter.MacroPcRangeHi = hi;
                            TestContext.Out.WriteLine($"----- UW WATCH: boundary trace 0x{lo:X8}..0x{hi:X8} cap {cap} B in 0x{bLo:X8}..0x{bHi:X8} (RETROCORE_ND5000_UWWATCH=range) -----");
                            // RETROCORE_ND5000_UWTRACE_AT=<hex P>: arm the microword state trace at the
                            // first boundary (inside the B window) whose P equals this, so the trace
                            // covers the instructions that follow - including a TRAP the macro rows
                            // cannot explain (B31 cause 3: CPU-STAT's last rows are `w1 =: $0x8000B88;
                            // ret` at 0x08004095 and then its trap handler's `entt` at 0x0800415A, and
                            // nothing in between says which trap or which instruction). Same file cap
                            // and teardown as the other arms (RETROCORE_ND5000_UWTRACE_LINES).
                            // Optional ":<n>" = arm on the n-th hit (default 1). CPU-STAT enters its trap
                            // handler twice; the first ENTT is clean and the second faults, so the first
                            // hit of the handler boundary is the wrong one to arm on.
                            string? traceAtEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_UWTRACE_AT");
                            uint traceAt = 0u;
                            int traceAtNth = 1;
                            if (!string.IsNullOrEmpty(traceAtEnv))
                            {
                                string[] tp = traceAtEnv.Split(':');
                                traceAt = Convert.ToUInt32(tp[0], 16);
                                if (tp.Length >= 2) traceAtNth = int.Parse(tp[1]);
                            }
                            int traceAtHits = 0;
                            string? peekEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_UWPEEK");
                            uint peekAt = string.IsNullOrEmpty(peekEnv) ? 0u : Convert.ToUInt32(peekEnv, 16);
                            adapter.MacroPcWatchHit = p =>
                            {
                                var r = cpuForWatch.Regs;
                                if (r.B < bLo || r.B > bHi) return;
                                if (traceAt != 0 && p == traceAt && _uwTrace == null && !_uwTraceDone && ++traceAtHits >= traceAtNth)
                                {
                                    _uwTrace = RetroCore.CPU.Microcode.ND5000UC.MicroStateTrace.ToFile(
                                        System.IO.Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? ".", "run-uwtrace-boundary.log"),
                                        @"E:\Dev\Ronny\ND5000UC\docs\MC\MICRO-5800-B30.LABE");
                                    cpuForWatch.StateTrace = _uwTrace;
                                    TestContext.Out.WriteLine($"----- UW TRACE ARMED at boundary P=0x{p:X8} L=0x{r.L:X8} B=0x{r.B:X8} -> run-uwtrace-boundary.log -----");
                                }
                                // A RING, not a first-N cap: the rows that matter are the LAST ones
                                // before the process died, and the program runs thousands of
                                // boundaries before that.
                                lock (_uwPcWatch) { if (_uwPcWatch.Count >= cap) _uwPcWatch.RemoveAt(0); }
                                var sb = new StringBuilder();
                                sb.Append($"  BOUNDARY P=0x{p:X8} L=0x{r.L:X8} B=0x{r.B:X8} R=0x{r.R:X8} Wrf=[");
                                for (int i = 0; i < r.Wrf.Length; i++)
                                    sb.Append(i == 0 ? "" : " ").Append($"{r.Wrf[i]:X8}");
                                sb.Append(']');
                                // The physical address P translates to THROUGH THE CPU'S OWN
                                // INSTRUCTION MAPPING, and the four bytes there: what the IDU will
                                // dispatch next. B31 cause 3: after `w1 =: $0x8000B88` at 0x08004095
                                // the state trace dispatched RETT (0o710) although the byte at
                                // 0x0800409B is 0x80 RET - this says whether the code page under P
                                // still holds CPU-STAT's bytes or something else was paged in.
                                // RETROCORE_ND5000_UWPEEK=<hexP>: at that boundary also show the frame words
                                // [B+0] PREVB / [B+4] RETA / [B+8] SP through inspection reads - what a
                                // RET stand-in dispatched there will read. B31 cause 5: CPU-STAT's `ret`
                                // at 0x08004159 (boundary 0x0800415A) did not transfer with
                                // B = 0x08001804, which is the stand-in's PREVB == 0 underflow arm.
                                if (peekAt != 0 && p == peekAt)
                                {
                                    uint fpa;
                                    string F(uint off) => cpuForWatch.TryTranslateForInspection(r.B + off, isInstruction: false, out fpa) ? $"0x{cpuForWatch.Memory.Read(fpa, 4):X8}@phys0x{fpa:X6}" : "(untr)";
                                    sb.Append($" PEEK [B+0]={F(0)} [B+4]={F(4)} [B+8]={F(8)}");
                                }
                                uint ipa;
                                if (cpuForWatch.TryTranslateForInspection(p, isInstruction: true, out ipa))
                                {
                                    try
                                    {
                                        sb.Append($" ifetch=0x{ipa:X6} bytes={cpuForWatch.Memory.Read(ipa, 1):X2} {cpuForWatch.Memory.Read(ipa + 1, 1):X2} {cpuForWatch.Memory.Read(ipa + 2, 1):X2} {cpuForWatch.Memory.Read(ipa + 3, 1):X2}");
                                    }
                                    catch (Exception ex) { sb.Append($" ifetch=0x{ipa:X6} (read failed: {ex.Message})"); }
                                }
                                else sb.Append(" ifetch=(untranslatable)");
                                lock (_uwPcWatch) _uwPcWatch.Add(sb.ToString());
                            };
                        }
                    }
                }
            }
            else
            {
                TestContext.Out.WriteLine("----- ROUND 1: macro CpuND500, emulated ACCP handlers -----");
                _att = _machine.AttachNd5000Cpu(
                    _octobus,
                    cpuNumber: 1,
                    mpmStart: MpmStart,
                    mpmSize: MpmSize,
                    startRunThread: startRunThread,
                    cpu: _nd5000cpu);
                _live = _att;
                // UNCAPPED MON TRAIL (2026-09-08). The bridge's in-test MonCallLog is a 512-line
                // ring, and on this ladder it evicts the BOOT-time swapper exchange - the very
                // lines that show which function codes SINTRAN hands the swapper at boot (the
                // microword round gets fn 5 then fn 3 there; what the macro round gets was not
                // recoverable). ND500_MONLOG=<path> streams every call and answer to a file; the
                // 3022 harness already opens it, this one never did.
                _att.Bridge?.OpenMonLogFromEnvironment();
            }

            if (UseRealAccp)
            {
                // A CARD NOBODY RUNS LOOKS EXACTLY LIKE A BROKEN ONE - AttachAccpFirmware says so
                // itself. instructionsPerClock MUST be non-zero or the firmware never advances,
                // frames pile into its 16-deep receive FIFO, and the symptom is a card that accepts
                // commands and answers none.
                _accpAtt = _machine.AttachAccpFirmware(
                    _live.Station, _octobus, instructionsPerClock: 64);
                TestContext.Out.WriteLine(
                    "----- ROUND 2: real 68000 ACCP firmware on the octobus, 64 instr/tick -----");
            }

            TestContext.Out.WriteLine(
                $"----- round mode: '{RoundMode}' microwordCpu={UseMicrowordCpu} realAccp={UseRealAccp} -----");

            // DETERMINISTIC IDLE SKIP - EXPERIMENT, env-gated, OFF unless asked for.
            //
            // WHY IT IS HERE (2026-09-04). Every forwarded monitor call costs a FIXED ~16,243,0xx
            // ND-100 instructions, measured to five significant figures on 52 of 65 stops in run332
            // and unchanged in run333. The cause is named in our own source, and was for months:
            // CpuND100.cs:809 says SINTRAN's level-0 idle loop is `ENT0 @011302o` - which is
            // 0x12C2, the address this harness's own PC histogram has been reporting all along -
            // and that "the emulator otherwise burns ~10150 instrs per 20ms RTC tick spinning
            // there, so RTC-timed monitor waits cost tens of millions of ND-100 instrs."
            //
            // ND100Machine.TryEnableDeterministicIdleSkip fires the RTC's next pulse directly
            // instead of executing those idle instructions. ONLY the microword boot probe has ever
            // called it; this harness never has.
            //
            // WHAT THIS DOES **NOT** DO, and the distinction matters more than the speed-up: it
            // makes the WAIT CHEAP, it does not remove the wait. SINTRAN still waits an RTC-timed
            // interval per monitor call, and WHY it does is still open. A run that gets further
            // because idle time got cheaper has NOT fixed anything - it has only stopped the window
            // from expiring first. Do not read a longer transcript as a working machine.
            //
            // Env-gated rather than switched on, because it changes the timing of the whole run and
            // the comparison against run332/run333 is only sound while it can be turned back off.
            string idleSkipEnv = Environment.GetEnvironmentVariable("RETROCORE_ND100_IDLE_SKIP");
            if (!string.IsNullOrEmpty(idleSkipEnv) && idleSkipEnv != "0")
            {
                bool armed = _machine.TryEnableDeterministicIdleSkip();
                TestContext.Out.WriteLine(
                    $"----- EXPERIMENT: deterministic idle skip requested, armed={armed} -----");
            }

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // DIAGNOSTIC: trace every octobus frame SINTRAN sends to the ND-5000 so we
            // can see the CPU-presence probe behind "No ND-500(0) CPU found".
            St!.FrameObserved += OnFrame;

            // DIAGNOSTIC: trace ND-100 writes near the candidate 5MPM parameter-area
            // addresses to locate where SINTRAN writes the VPARP test word.
            _octobus.TraceMpmWrites = true;

            // WHO ZEROES THE SWAPPER'S SWPINFO. The stall (standoff 218) turns on one cell:
            // ND-100 physical 0x428DB8 is written 00 00 8E 30 by SINTRAN and then zeroed, all
            // four bytes, twice, each time immediately before LNEWSWAP's first gate reads zero
            // and parks the swapper.
            //
            // Neither the guest PC nor the thread id can name that writer. The writes log's pc
            // comes from a static CpuND100.DiagCurrentPC, and NDBusOctobus's own comment records
            // a previous session measuring a READ instruction at the head of a write log. The
            // thread id fails too: our C# runs on the ND-100 thread inside IOX handlers and the
            // octobus station's mailbox work, so a guest instruction and the emulator servicing a
            // device look identical. A managed stack says which.
            //
            // PortAWriteCaptureEnabled has to be on because the CALL SITE in ND100Memory is
            // gated on it - but the Port-A window is left EMPTY (Lo == Hi) so it stores nothing
            // and costs nothing; only the stack capture, keyed on its own address, does work.
            _octobus.WriterStackCaptureAddr = 0x428DB8;
            _octobus.CellProbeAddr = 0x428DBA;   // the LOW half - the one holding 0x8E30
            // OVERRIDE for the B12 hunt (2026-09-06). This probe records every access to one cell
            // WITH THE ACCESSING PC, both directions, so pointing it at the domain message's MCNO
            // word (base 0x428E30 + MCNO(11) * 2 = 0x428E46) names the routine that picks that
            // message up.
            //
            // CORRECTION, run398: an earlier note here said run396 showed the driver "only ever
            // services the SWAPPER's message (0x428D30), every MCHANDEL entry takes the N5SWAP
            // branch". That reading was WRONG and is withdrawn - an arm placed on a TEST counts
            // every call that REACHES the test, not the calls that take the branch. This probe
            // then answered the real question: MCHANDEL's own MCNO load (pc=0xBEA7, PIL=12) reads
            // the DOMAIN message 14 times, and the register rows carry the real MON numbers
            // (0o50, 0o143, 0o262, 0o312, 0o321, 0o377). The driver does see the domain's calls.
            string cellProbeEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_CELLPROBE");
            if (!string.IsNullOrEmpty(cellProbeEnv))
            {
                _octobus.CellProbeAddr = Convert.ToUInt32(cellProbeEnv, 16);
                TestContext.Out.WriteLine($"----- CELL PROBE OVERRIDE: 0x{_octobus.CellProbeAddr:X8} -----");
            }

            // MULTI-PC WATCH from the environment, armed here so it works in EVERY bed in this
            // file. The big hand-written PC-watch arm block lives only in the short bring-up bed,
            // which is a degraded machine, so the full ladder could never arm PC watches at all.
            //
            // RETROCORE_ND5000_PCWATCH=<hex>[:<name>][,<hex>[:<name>]]...   up to 32 entries
            //   e.g. 851F:ILLAD,9382:EE153,9011:ERR_ZAREG,6AE6:SEM46
            //
            // WHY (2026-09-06): B12 was testing one candidate address per run, and a run is about
            // seven minutes. Worse, a candidate derived from an NPL LISTING address can miss for a
            // reason that has nothing to do with the theory - listing addresses are STATEMENT
            // level, so a zero hit can mean "not on an executed word" rather than "not executed".
            // Arming every candidate at once makes the comparison between them the measurement,
            // which is what actually discriminates: one site hitting exactly twice among several
            // that hit zero says far more than a single zero ever can.
            string pcWatchEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_PCWATCH");
            if (!string.IsNullOrEmpty(pcWatchEnv))
            {
                string[] entries = pcWatchEnv.Split(',');
                for (int i = 0; i < entries.Length; i++)
                {
                    string entry = entries[i].Trim();
                    if (entry.Length == 0) continue;
                    int colon = entry.IndexOf(':');
                    string hex = colon < 0 ? entry : entry.Substring(0, colon);
                    string name = colon < 0 ? entry : entry.Substring(colon + 1);
                    ushort wpc = Convert.ToUInt16(hex, 16);
                    RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(wpc, name);
                    TestContext.Out.WriteLine(
                        $"----- PC WATCH ARMED: 0x{wpc:X4} (0o{Convert.ToString(wpc, 8)}) '{name}' -----");
                }
            }

            // PHYSICAL WRITE WATCH on ONE ND-100 word, armed here so it works in EVERY bed in this
            // file, same reason as the path trace below.
            //
            // RETROCORE_ND5000_MEMWATCH=<physicalWordAddrHex>[:<maxRows>]
            //   e.g. 214724:64 = the FUNCV low half of the ND-500 process message.
            //
            // UNITS MATTER AND ARE EASY TO GET WRONG: CpuND100.WritePhysicalMemory compares
            // DiagMemWatchAddr against a physical WORD address (it writes a ushort), while the
            // servicer's msgByteAddress is a BYTE address in the 5MPM window. So the word to watch
            // is (msgByteAddress / 2) + <word offset>, NOT msgByteAddress + something.
            //
            // WHY THIS EXISTS (2026-09-06): B12 - who composes FUNCV=0x6B, SINTRAN error 153B
            // "illegal address reference in monitor call". Three PC-based theories died in a row
            // (137441, the 137442 fork, MONICO - the last with A=0 at all 29 entries), and run403
            // also showed a logical PC decodes differently per level, so PC triggers are the wrong
            // instrument for "who wrote this value". A physical write watch is level-proof and
            // records the guest PC and PIL of the writer directly.
            // LOGICAL write watch: RETROCORE_ND5000_LOGWATCH=<logicalOctal>[:<pil>[:<maxRows>]]
            //   e.g. 176134:1  = the cell GLAPP tests before answering 153B, on background level.
            // Address is OCTAL here because every SINTRAN address in this investigation is octal;
            // the physical watch takes hex because its addresses come from the servicer.
            string logWatchEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_LOGWATCH");
            if (!string.IsNullOrEmpty(logWatchEnv))
            {
                string[] lwParts = logWatchEnv.Split(':');
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr = Convert.ToUInt32(lwParts[0], 8);
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchPil =
                    lwParts.Length > 1 ? Convert.ToInt32(lwParts[1], 10) : -1;
                if (lwParts.Length > 2)
                    RetroCore.CPU.ND100.CpuND100.DiagLogWatchMax = Convert.ToInt32(lwParts[2], 10);
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchLog.Clear();
                RetroCore.CPU.ND100.CpuND100.DiagLogWatchHits = 0;
                TestContext.Out.WriteLine(
                    $"----- LOG WATCH ARMED: logical 0o{Convert.ToString((int)RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr, 8)}"
                    + $" pil={RetroCore.CPU.ND100.CpuND100.DiagLogWatchPil} -----");
            }

            // LOGICAL READ watch: RETROCORE_ND5000_LOGREAD=<logicalOctal>[:<pil>[:<maxRows>]]
            // Answers "what did the reader GET and from which physical cell" - the half the write
            // watch cannot supply.
            // RETROCORE_ND5000_MONDETAIL=<monNumberOctal> logs a detail row per execution of that
            // ND-100 monitor call, so one execution can be told from another.
            string monDetailEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_MONDETAIL");
            if (!string.IsNullOrEmpty(monDetailEnv))
            {
                RetroCore.CPU.ND100.CpuND100.DiagNd100MonDetailNumber = Convert.ToInt32(monDetailEnv, 8);
                RetroCore.CPU.ND100.CpuND100.DiagNd100MonDetailLog.Clear();
                TestContext.Out.WriteLine(
                    $"----- ND-100 MON DETAIL ARMED: MON {monDetailEnv}B -----");
            }

            string logReadEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_LOGREAD");
            if (!string.IsNullOrEmpty(logReadEnv))
            {
                string[] lrParts = logReadEnv.Split(':');
                RetroCore.CPU.ND100.CpuND100.DiagLogReadAddr = Convert.ToUInt32(lrParts[0], 8);
                RetroCore.CPU.ND100.CpuND100.DiagLogReadPil =
                    lrParts.Length > 1 ? Convert.ToInt32(lrParts[1], 10) : -1;
                if (lrParts.Length > 2)
                    RetroCore.CPU.ND100.CpuND100.DiagLogReadMax = Convert.ToInt32(lrParts[2], 10);
                RetroCore.CPU.ND100.CpuND100.DiagLogReadLog.Clear();
                RetroCore.CPU.ND100.CpuND100.DiagLogReadHits = 0;
                TestContext.Out.WriteLine(
                    $"----- LOG READ ARMED: logical 0o{Convert.ToString((int)RetroCore.CPU.ND100.CpuND100.DiagLogReadAddr, 8)}"
                    + $" pil={RetroCore.CPU.ND100.CpuND100.DiagLogReadPil} -----");
            }

            string memWatchEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_MEMWATCH");
            if (!string.IsNullOrEmpty(memWatchEnv))
            {
                string[] mwParts = memWatchEnv.Split(':');
                RetroCore.CPU.ND100.CpuND100.DiagMemWatchAddr = Convert.ToUInt32(mwParts[0], 16);
                if (mwParts.Length > 1)
                {
                    RetroCore.CPU.ND100.CpuND100.DiagMemWatchMax = Convert.ToInt32(mwParts[1], 10);
                }
                RetroCore.CPU.ND100.CpuND100.DiagMemWatchLog.Clear();
                RetroCore.CPU.ND100.CpuND100.DiagMemWatchHits = 0;
                TestContext.Out.WriteLine(
                    $"----- MEM WATCH ARMED: physWord=0x{RetroCore.CPU.ND100.CpuND100.DiagMemWatchAddr:X6}"
                    + $" (0o{Convert.ToString((int)RetroCore.CPU.ND100.CpuND100.DiagMemWatchAddr, 8)})"
                    + $" max={RetroCore.CPU.ND100.CpuND100.DiagMemWatchMax} -----");
            }

            // BOUNDED (PC, PIL) PATH TRACE, armed here so it works in EVERY bed in this file -
            // the big PC-watch arm block lives only in the short bring-up and two runs were lost
            // to arming a probe in the test that was not the one being run.
            //
            // RETROCORE_ND5000_PATHTRACE=<pcHex>[:<pil>[:<len>[:<runs>]]]
            //   e.g. BE86:12:400:3  = MCHANDEL entry (kallsyms MCHAN 0xBE86) at level 12,
            //                         400 instructions per window, the first 3 windows.
            //
            // WHY: five runs went on arming individual addresses obtained by adding the +0o200
            // link shift to NPL LISTING line numbers. Listing addresses are STATEMENT-level and
            // FI/THEN lines emit no code, so a zero hit there means "my address is not on an
            // executed word", not "that branch was not taken". Recording the executed path itself
            // removes the guess.
            string pathTraceEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_PATHTRACE");
            if (!string.IsNullOrEmpty(pathTraceEnv))
            {
                string[] parts = pathTraceEnv.Split(':');
                ushort trigPc = Convert.ToUInt16(parts[0], 16);
                int trigPil = parts.Length > 1 ? Convert.ToInt32(parts[1], 10) : -1;
                int trigLen = parts.Length > 2 ? Convert.ToInt32(parts[2], 10) : 400;
                int trigRuns = parts.Length > 3 ? Convert.ToInt32(parts[3], 10) : 3;
                // Fifth field: how many instructions BEFORE the trigger to keep. The forward
                // window cannot say how control reached the trigger, and guessing a caller and
                // re-arming costs a whole run per frame - which guessed wrong twice, once from a
                // stale L register and once from three hit addresses that looked consecutive but
                // jump apart.
                int trigBack = parts.Length > 4 ? Convert.ToInt32(parts[4], 10) : 0;
                // Sixth field: a PHYSICAL trigger address in OCTAL. When present the trace fires on
                // that physical word instead of on the logical pc, which is the only way to isolate
                // paged background code - the same logical PC maps elsewhere from moment to moment.
                RetroCore.CPU.ND100.CpuND100.DiagPathTracePa =
                    parts.Length > 5 ? Convert.ToInt32(parts[5], 8) : -1;
                RetroCore.CPU.ND100.CpuND100.DiagPathTraceArm(trigPc, trigPil, trigLen, trigRuns, trigBack);
                TestContext.Out.WriteLine(
                    $"----- PATH TRACE ARMED: pc=0x{trigPc:X4} (0o{Convert.ToString(trigPc, 8)}) "
                    + $"pil={trigPil} len={trigLen} runs={trigRuns} back={trigBack} -----");
            }
            else
            {
                RetroCore.CPU.ND100.CpuND100.DiagPathTraceReset();
            }
            // OBJECT-LEVEL watch: catches EVERY writer of this cell whichever port it
            // arrives on. Every earlier instrument hung off the ND-100 path and was blind
            // to Port B. [standoff 224]
            //
            // ARM BY MACHINE ADDRESS. This used to read "0x428DBA - 0x420000 = 0x8DBA is the
            // offset inside the bank", and that subtraction is the WRONG FOLD: the bank masks
            // (FilterAddress = address AND _addressBitsMask), and the 5MPM is 8 MB long, so the
            // mask is 0x7FFFFF and the real offset is 0x028DBA. The watch was therefore armed on
            // a cell nobody was writing, and its one recorded hit was an unrelated address
            // aliasing into 0x008DBA - which read as this instrument CONTRADICTING the ND-100
            // cell probe about the machine, when it was simply pointed elsewhere. [standoff 226]
            if (_octobus.DeviceRAM != null)
            {
                // RETROCORE_ND5000_RAMWATCH=<hex machine address> re-points this watch.
                //
                // WHY IT IS NEEDED (B12, 2026-09-07). The cell-writer report used for the PST
                // entries runs off PortAWriteCapture, which is the ND-100 SIDE ONLY. Watching
                // PSN 6's entry that way showed its last write as ZERO, while the end-of-run dump
                // reads it as 0x400000BA - the two can only both be true if something wrote it on
                // a path that capture cannot see, i.e. the ND-500 side (Port B). A port-blind
                // instrument reporting "no writes" is a statement about the instrument.
                //
                // THIS watch sits in the RAM object itself, so it catches every writer whichever
                // port the write arrives on, and it records a stack trace for the exact cell -
                // which names the emulator path, not just a guest PC.
                string ramWatchEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RAMWATCH");
                uint ramWatchAddr = string.IsNullOrWhiteSpace(ramWatchEnv)
                    ? 0x428DBAu
                    : Convert.ToUInt32(ramWatchEnv.Trim().Replace("0x", string.Empty), 16);
                uint armed = _watchRam.WatchWriteAtMachineAddress(ramWatchAddr);

                // ND-500-SIDE WATCH on the swapper's SWPINFO variable, physical 0x0004D8B4.
                // Standoff 254: the answer writes 0x00008E30 there, it reads back correctly by
                // BOTH paths, and the guest reads ZERO from it on the next monitor call - so it is
                // cleared while the guest runs. Name the writer instead of theorising; this is
                // what ended the ND-100-side hunt in one run (standoff 241).
                // RETROCORE_ND5000_ND500WATCH=<hex ND-500 physical> re-points this watch.
                //
                // WHY (B12, 2026-09-07): the PST entry for LED's segment is written correctly
                // (0x40000FF9, pfn 0xFF9 -> physical 0x7FC800, where the program's data really is)
                // and then CLEARED, and the RAM-object stacks show BOTH writes coming from
                // CpuND500.ExecuteDecodedInstruction - i.e. the ND-500 guest, which at that point
                // is the SWAPPER. The RAM watch names the emulator path but not the guest
                // instruction; THIS watch records P, which is the missing half.
                // PSN 11's entry is ND-500 physical 0x0003A02C (PSTP 0x0003A000 + 11*4).
                string nd500WatchEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_ND500WATCH");
                RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddr =
                    string.IsNullOrWhiteSpace(nd500WatchEnv)
                        ? 0x0004D8B4u
                        : Convert.ToUInt32(nd500WatchEnv.Trim().Replace("0x", string.Empty), 16);
                if (!string.IsNullOrWhiteSpace(nd500WatchEnv))
                    RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchMax = 200;
                RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchLog.Clear();
                _watchRam.WatchWriteSpan = 4;   // widen: silence at one offset is a claim about the offset
                // RETROCORE_ND5000_RAMWATCHNZ=1 drops writes of zero and raises the cap. The log
                // holds a stack trace per entry, so a bulk memory-clear over the watched cell
                // fills the default 40 with `:= 0x00` and truncates before anything else -
                // measured on a PST entry, where every one of the 40 was a clearing write and the
                // question was who writes a NON-ZERO entry.
                // The CAP is raised whenever this watch is aimed deliberately, with or without the
                // non-zero filter. MEASURED 2026-09-07: with the filter ON, PSN 11's entry is
                // written 0x40 .. 0x0F 0xF9 = 0x40000FF9 (pfn 0xFF9 -> physical 0x7FC800, exactly
                // where the program's data is) - yet the end-of-run dump reads that entry as ZERO.
                // The clearing write is what the filter hides, so the ORDERED sequence with zeros
                // included is the measurement that says when it is lost, and 40 entries cannot
                // hold it.
                bool ramWatchNonZero = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RAMWATCHNZ") == "1";
                _watchRam.WatchWriteNonZeroOnly = ramWatchNonZero;
                _watchRam.WatchWriteMax =
                    string.IsNullOrWhiteSpace(ramWatchEnv) ? 40 : 400;
                TestContext.Out.WriteLine(
                    $"----- RAM watch armed on bank #{_watchRam.InstanceId} "
                    + $"machine 0x{ramWatchAddr:X8} -> folded offset 0x{armed:X6} span 4 -----");
            }
            _octobus.PortAWriteCaptureEnabled = true;
            _octobus.PortACaptureLo = 0;
            _octobus.PortACaptureHi = 0;

            // Never-evicted writes-only log. It USED TO RUN ON THE DEFAULT FILTER, and the default
            // filter made it unable to answer the question the comment above says it exists for.
            //
            // NDBusOctobus gates this log to [WriteLogFilterLo..WriteLogFilterHi), default
            // [0x420000..0x42E000) - the mailbox neighbourhood. But the VPARP parameter area sits at
            // the LPARP pointer, live value 0x00018000, which maps to 0x420000 + 0x18000 = 0x438000.
            // THAT IS ABOVE 0x42E000, so SINTRAN's write of the VPARP test word was never recorded,
            // and the log came back silent about it.
            //
            // A silent log is not evidence of a silent machine. Read naively it says "SINTRAN never
            // writes the test word", which is a conclusion about the FILTER, not about SINTRAN.
            // (2026-08-27: half an hour of harness runs spent on a capture that could not see the
            // cell under investigation.)
            //
            // Widened to the first 256 KB of the window so it covers BOTH the mailbox neighbourhood
            // and the ACCP parameter area. Still bounded - an unbounded log over an 8 MB window
            // during a CS-load would drown the interesting writes in microcode staging traffic,
            // which is why the narrow default existed in the first place.
            _octobus.WriteLogFilterLo = 0x00420000;
            _octobus.WriteLogFilterHi = 0x00460000;
            // CAP RAISED from the built-in 1,000,000 (2026-08-29). At 1M the log SATURATED
            // before the run reached the thing under investigation, and the proof is that two
            // runs against DIFFERENT PACKS - one bailing at define-swap-file, one running on to
            // a place-domain stall - produced logs whose first 575,205 lines were IDENTICAL and
            // whose PC histograms matched to the digit. The budget was spent on boot traffic
            // common to both, so nothing in it could speak to what made them differ.
            //
            // 8M entries at 12 bytes is ~96 MB, which this harness can afford; the run already
            // carries a 16 MB ND-5000 memory and a 75 MB pack. If a future run saturates THIS
            // cap the histogram's own total-vs-log-total line will still read [consistent] -
            // saturation is not a mismatch - so check the total against the cap, not the line.
            _octobus.WriteLogCap = 8_000_000;
            _octobus.WriteLogEnabled = true;

            // DIAGNOSTIC: log every mailbox MICFU the servicer processes, so we can see
            // whether 3RMICV (read-micro-version) actually runs over the octobus - and
            // what version/CPUPAR we hand back (the "Wrong microprogram" suspect).
            St!.Servicer.MessageProcessed += OnServicerMessage;

            // ORDER-FAITHFUL TWIN [standoff section 160]. MessageProcessed fires on the SERVED
            // path only, so 3START and 3MONCO - whose cases return early - never appear in the
            // MICFU trace even though the tally counts them. This one fires for every message, so
            // the trace can finally be read for ORDER, which is what decides whether THA is zero
            // at start time because nothing loaded it or because the DIT writes had not happened
            // yet.
            St!.Servicer.MessageObserved += OnServicerMessageObserved;

            // DIAGNOSTIC: capture every frame the station sends TO the ND-100 (what
            // SINTRAN's 5OMBREAD reads) - to find which reply it decodes as the
            // "Wrong microprogram" OCB fault.
            _octobus.TraceInboundFrames = true;

            // Mount FROM DATA (in-memory, non-destructive), then raw block-0 boot.
            // ── NLL distribution floppy (product 210319, LINKAGE-LOADER) ──────────────────
            // Ronny directive 2026-07-28: install this the REAL way - attach the floppy and run
            // the product installer inside SINTRAN. Do NOT use ndtool to push files into the
            // pack: ndtool writes sparse files FULL, so LINKAGE-LOAD-H02:DSEG (44 pages sparse)
            // expands to roughly 1067 pages against DOMAIN-USER's 1000-page quota, and
            // DEFINE-STANDARD-DOMAIN is a Monitor RUN-TIME table ndtool cannot touch at all.
            //
            // KNOWN RISK, and why this is OPT-IN: the 3022 harness records (2026-07-19) that
            // "mounting the NLL floppy on fd0 CRASHES SINTRAN boot (FloppyDMA + media, hard host
            // crash)" - that crash is the reason the ndtool route was invented. That note predates
            // a lot of fixes and has NOT been re-tested, so this is gated behind
            // RETROCORE_NLL_FLOPPY=1 rather than made unconditional: if it still crashes, it must
            // not take the whole octobus investigation down with it.
            //
            // "FX" (created above) is an NDBusFloppyDMA registered under bus type "FD" -> unit
            // name "FD0". Media: the 210319H02-XX-01D distribution floppy, volume label verified
            // with ndtool (8 files under FLOPPY-USER).
            if (Environment.GetEnvironmentVariable("RETROCORE_NLL_FLOPPY") == "1")
            {
                if (File.Exists(NllFloppyPath))
                {
                    byte[] fdData = File.ReadAllBytes(NllFloppyPath);
                    bool fdOk = _machine.AttachDeviceFile("FD0", NllFloppyPath, fdData, loadBootStrap: false);
                    TestContext.Out.WriteLine(
                        $"----- NLL floppy attach FD0 = {fdOk} ({fdData.Length:N0} bytes) {NllFloppyPath} -----");
                    if (!fdOk)
                        TestContext.Out.WriteLine($"----- attach error: {_machine.LastAttachError} -----");
                }
                else
                {
                    TestContext.Out.WriteLine($"----- NLL floppy NOT FOUND at {NllFloppyPath} - not attached -----");
                }
            }

            // ── ANY product floppy on FD0, by path ────────────────────────────────────────
            // RETROCORE_ND5000_FLOPPY=<full path to a .img>
            //
            // WHY THIS EXISTS: LED-B03 is registered in the pack's DESCRIPTION-FILE:DESC with its
            // segment records naming `(211160B03-XX-01D:FLOPPY-USER)LED-B03`, so `place-domain
            // LED-B03` answers DIRECTORY NOT ENTERED until that volume is mounted AND entered.
            // The media does exist on this box - D:\ND\500\LED\211160B03-XX-01D.img - so the
            // defect was a missing bring-up step, not missing files.
            //
            // Deliberately a PATH and not a product name: the NLL block above resolves ONE
            // hard-wired product, and when that media moved the run printed "NOT FOUND ... not
            // attached" and carried on, so a missing fixture and a real defect produced the same
            // transcript. Here a path that does not exist FAILS the run instead of being skipped.
            //
            // Still opt-in, for the reason the NLL block is opt-in: the 3022 harness recorded
            // (2026-07-19) that mounting a floppy on fd0 crashed the SINTRAN boot. That note
            // predates many fixes and has not been re-tested, and it must not be able to take the
            // whole octobus investigation down by default.
            string? floppyPath = Environment.GetEnvironmentVariable("RETROCORE_ND5000_FLOPPY");
            if (!string.IsNullOrEmpty(floppyPath))
            {
                Assert.That(File.Exists(floppyPath), Is.True,
                    $"RETROCORE_ND5000_FLOPPY names a file that does not exist: {floppyPath}");
                byte[] fpData = File.ReadAllBytes(floppyPath);
                bool fpOk = _machine.AttachDeviceFile("FD0", floppyPath, fpData, loadBootStrap: false);
                TestContext.Out.WriteLine(
                    $"----- floppy attach FD0 = {fpOk} ({fpData.Length:N0} bytes) {floppyPath} -----");
                Assert.That(fpOk, Is.True, $"failed to mount the floppy on FD0: {_machine.LastAttachError}");
                _floppyAttached = true;
            }

            byte[] data = File.ReadAllBytes(img!);
            bool mounted = _machine.AttachDeviceFile("BD0", img!, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount BIGDISK0-L on bd0: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");
        }

        /// <summary>Set once the machine exists, so TearDown reports IO-device Clock() faults.</summary>
        private bool _reportClockFaults;

        /// <summary>
        /// Report any IO device whose Clock() threw and was isolated by ClockIODevices.
        /// This is the ONLY way the harness can tell apart:
        ///   "a device threw, isolation kept the terminals alive"  (isolation is the fix)
        ///   "nothing threw at all"                                (something else changed)
        /// Logger.Log does not reach test output, so without this a green run proves nothing
        /// about WHY it went green.
        /// </summary>
        private void ReportClockFaults()
        {
            if (!_reportClockFaults || _machine == null) return;
            var faults = _machine.ClockFaults;
            TestContext.Out.WriteLine($"----- IO device Clock() faults isolated: {faults.Count} -----");
            for (int i = 0; i < faults.Count; i++)
                TestContext.Out.WriteLine(faults[i]);
            if (faults.Count == 0)
                TestContext.Out.WriteLine("(none - no IO device Clock() ever threw in this run)");
        }

        [TearDown]
        public void TearDown()
        {
            // BEFORE any detach: report whether isolation actually caught anything this run,
            // and dump the copy-family payload ring.
            ReportClockFaults();
            ReportCopyLog();

            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
            if (St != null)
            {
                St.FrameObserved -= OnFrame;
                // Symmetry with Setup: the servicer callback was subscribed there and was
                // NEVER unsubscribed, so every previous test's handler stayed attached to a
                // station this test no longer owns.
                if (St.Servicer != null)
                    St.Servicer.MessageProcessed -= OnServicerMessage;
            }
            _machine?.DetachAllNd5000Cpus(); // cooperative stop of the ND-5000 run thread

            // ── TEST ISOLATION (2026-07-29) ───────────────────────────────────────────
            // MEASURED: running Boot_To_SintranRunning_* FIRST in the same process leaves
            // the NEXT test's ND-100 console able to PRINT but unable to ACCEPT KEYSTROKES
            // - the login ESC produces nothing and every later step reports STALL. Running
            // the same test alone passes (login OK, status OK, start-swapper OK), at HEAD
            // and in the working tree alike, so this is contamination between tests, NOT a
            // code regression. It invalidated an entire session of octobus/swapper
            // measurements before it was caught.
            //
            // TearDown previously never stopped the machine at all: it unhooked two events
            // and detached the ND-5000 CPUs, then dropped a fully-constructed ND100Machine
            // - devices, threads and any process-wide registration included - on the floor
            // for the GC. Stop() is the machine's own orderly-shutdown path.
            //
            // NOT YET ESTABLISHED: exactly WHICH piece of leaked state kills terminal
            // input. Stop() is the correct thing to do regardless and is measured below;
            // if a pairwise run still fails, the leak is deeper than machine shutdown and
            // this comment must NOT be read as a proven fix.
            if (_machine != null)
            {
                try
                {
                    _machine.StopCpu("test teardown");
                }
                catch (Exception ex)
                {
                    // A throwing Stop() must not mask the test's own result.
                    TestContext.Out.WriteLine($"----- TearDown: machine.Stop() threw: {ex.GetType().Name}: {ex.Message} -----");
                }
            }

            // Drop every reference so a leaked handler cannot resurrect the old machine and
            // so the next test's Setup starts from a known-null state.
            _att = null!;
            _hwAtt = null;
            _accpAtt = null;
            _live = null!;
            _octobus = null;
            _machine = null;
            _pumpedOnce = false;
            _reportClockFaults = false;
            // Sticky one-shot capture - NUnit reuses ONE fixture instance for the whole class,
            // so without this the second test would report the FIRST test's swapper list.
            _swapperListSnapshot = null;
            lock (_consoleLock) _console.Clear();
        }

        // ── console plumbing ──
        private void OnConsoleChar(int deviceId, char c) { lock (_consoleLock) _console.Append(c); }

        /// <summary>Log one inbound octobus frame with the current console position, so frames can
        /// be correlated with what was on screen (e.g. the @nd-500 presence probe). Decodes the
        /// C/B/E/K/M/S control bits, the station field (bits 13:8) and the INFO byte (bits 7:0).</summary>
        private void OnFrame(ushort frame, byte src)
        {
            lock (_consoleLock)
            {
                int pos = _console.Length;
                char c = (frame & 0x8000) != 0 ? 'C' : '.';
                char b = (frame & 0x4000) != 0 ? 'B' : '.';
                char e = (frame & 0x0080) != 0 ? 'E' : '.';
                char k = (frame & 0x0040) != 0 ? 'K' : '.';
                char m = (frame & 0x0020) != 0 ? 'M' : '.';
                char s = (frame & 0x0010) != 0 ? 'S' : '.';
                int station = (frame >> 8) & 0x3F;
                int info = frame & 0xFF;
                _frames.AppendLine($"[cpos {pos,6}] 0x{frame:X4} src={src,2} st={station,2} info=0x{info:X2} [{c}{b}{e}{k}{m}{s}]");
            }
        }

        private string FramesText() { lock (_consoleLock) return _frames.ToString(); }

        /// <summary>Record one mailbox MICFU the servicer processed (was 3RMICV ever run?).</summary>
        /// <summary>
        /// Dump the servicer's copy-family ring: direction, resolved addresses, byte count and
        /// the first 32-bit word actually moved. This is what identifies WHICH block SINTRAN is
        /// touching - addresses alone do not.
        /// </summary>
        private void ReportCopyLog()
        {
            var log = St?.Servicer?.CopyLog;
            if (log == null) return;
            TestContext.Out.WriteLine($"----- servicer copy-family log: {log.Count} transfers -----");
            for (int i = 0; i < log.Count; i++)
                TestContext.Out.WriteLine($"{i,3}  {log[i]}");

            // INLINE-BUFFER TRAIL - every MON 504B/511B/512B buffer copy attempt, including the
            // declines and the reason. Five different ways this path can do nothing all look the
            // same from outside: SINTRAN takes the inline arm regardless and prints whatever is
            // already in the message.
            var inlineLog = St?.Servicer?.InlineBufferLog;
            if (inlineLog != null)
            {
                TestContext.Out.WriteLine($"----- inline buffer copies (504B/511B/512B): {inlineLog.Count} -----");
                if (inlineLog.Count == 0)
                {
                    TestContext.Out.WriteLine(
                        "  NONE - the inline-copy arm was never entered at all, so the MON never "
                        + "matched the set or the argument shape.");
                }
                for (int i = 0; i < inlineLog.Count; i++)
                    TestContext.Out.WriteLine($"{i,3}  {inlineLog[i]}");
            }

            // PCB STACK-FIELD WATCH - every octobus write that covers pcb_tos/pcb_ll/pcb_hl,
            // with what the three fields hold after it. Printed from HERE for the same reason
            // the bridge log is (see the note below): this helper's output is demonstrably
            // present in the run being debugged, and a probe that writes where the lane does
            // not read returns a confident empty answer. The question it settles: the domain's
            // PCB dumps TOS=0/LL=0/HL=0 while THA and TEMM in the same PCB are correct, and a
            // zero TOS makes ENTS report a stack overflow on EVERY frame.
            // TOS PROVENANCE. Printed from the same helper as everything else here, because a
            // probe that writes where the lane does not read returns a confident empty answer.
            // The question: cpu-stat sets its own TOS with `tos:=` after MON 422B GSWSP, and by
            // the time GETB runs TOS reads 0 - so GETB reads its freelist head at address 12 and
            // returns a garbage pointer. "Never set" and "set then cleared" have different fixes
            // and the same final zero; only the ordered trail separates them.
            var tosTrail = _att?.Cpu?.Registers?.TosTrail;
            if (tosTrail != null)
            {
                TestContext.Out.WriteLine($"----- TOS changes: {tosTrail.Count} -----");
                if (tosTrail.Count == 0)
                {
                    TestContext.Out.WriteLine(
                        "  NONE - TOS was never written by anything, so it is still its reset value.");
                }
                for (int i = 0; i < tosTrail.Count; i++)
                    TestContext.Out.WriteLine($"{i,3}  {tosTrail[i]}");
            }

            // TRAP-ENABLE TRAIL - OTE1 and THA, the two halves of the gate that decides whether
            // a trap reaches the program's own handler. cpu-stat's heap allocator depends on it:
            // the first GETB on a fresh heap correctly raises STO and the program's handler is
            // meant to grow the heap through MON 422B GSWSP and retry.
            var teTrail = _att?.Cpu?.Registers?.TrapEnableTrail;
            if (teTrail != null)
            {
                TestContext.Out.WriteLine($"----- OTE1/THA changes: {teTrail.Count} -----");
                if (teTrail.Count == 0)
                {
                    TestContext.Out.WriteLine(
                        "  NONE - neither register was ever written, so both are still their reset value.");
                }
                for (int i = 0; i < teTrail.Count; i++)
                    TestContext.Out.WriteLine($"{i,3}  {teTrail[i]}");
            }

            // GETB ENTRY TRAIL - see Registers.GetbTrail. Says which of the three states the
            // allocator is in, where a missing ND500_HEAPLOG file cannot.
            var getbTrail = _att?.Cpu?.Registers?.GetbTrail;
            if (getbTrail != null)
            {
                TestContext.Out.WriteLine($"----- GETB executions: {getbTrail.Count} -----");
                if (getbTrail.Count == 0)
                {
                    TestContext.Out.WriteLine(
                        "  NONE - no GETB instruction was executed by any process in this run.");
                }
                for (int i = 0; i < getbTrail.Count; i++)
                    TestContext.Out.WriteLine($"{i,3}  {getbTrail[i]}");
            }

            var pcbLog = St?.Servicer?.PcbStackFieldLog;
            if (pcbLog != null)
            {
                TestContext.Out.WriteLine(
                    $"----- PCB stack-field writes (TOS@0xBC LL@0xC0 HL@0xC4): {pcbLog.Count} -----");
                if (pcbLog.Count == 0)
                {
                    TestContext.Out.WriteLine(
                        "  NONE - no octobus write ever covered those offsets, so SINTRAN never "
                        + "delivered a stack limit for this PCB (as opposed to delivering one that "
                        + "was later cleared).");
                }
                for (int i = 0; i < pcbLog.Count; i++)
                    TestContext.Out.WriteLine($"{i,3}  {pcbLog[i]}");
            }

            // THE BRIDGE'S OWN MON-CALL LOG, printed from a helper this test DEMONSTRABLY calls.
            //
            // `ApplyRestartWriteBack` logs every restart write-back into `Bridge.MonCallLog`, and
            // the CLASSIC lane prints it - 124 lines, 60 of them `@0x080240B4:=0x00210718`, which
            // is the value that lets its swapper progress. This lane has never printed it, so
            // grepping our output for "RESTART write-back" returned zero and read exactly like
            // "the write-back never runs".
            //
            // It was first added beside the OUTCOME report, which belongs to a DIFFERENT test
            // method - so the second attempt printed nothing either, and for a THIRD reason.
            // Three indistinguishable zeros: path not taken, log not printed, printer not called.
            // Hence this sits in ReportCopyLog, whose output is visibly present in the run being
            // debugged. [standoff 250/251]
            // ND-500 physical write watch, dumped from the SAME helper as the bridge log -
            // chosen because this helper's output is visibly present in the failing run (251).
            // CONTEXT BLOCKS for the swapper (process 0) and the DOMAIN (process 1).
            //
            // Standoff 261/262: the domain protect-violates on its first instruction carrying
            // B=0x08024278 R=0x08024300 - the SWAPPER's registers - while its capability comes
            // from its own PS=10. StartProcessFromContextBlock loads B at +0x08 and R at +0x0C,
            // so it loads whatever the block holds; this separates "the block carries the
            // swapper's registers" from "the load did not overwrite them".
            //
            // Printed from HERE, not from the start-swapper report where it was first placed:
            // that section belongs to a different test and printed nothing, which is the same
            // mistake as standoff 251. Checking that a HELPER exists is not checking that its
            // CALL SITE runs in the test being debugged.
            if (St != null && _att?.Cpu != null)
            {
                uint ctxB = St!.LoadedContextBlockBase;
                TestContext.Out.WriteLine($"----- context blocks (base=0x{ctxB:X8}) -----");
                if (ctxB == 0)
                    TestContext.Out.WriteLine("  (LoadedContextBlockBase is 0 - no block was ever loaded)");
                else
                {
                    TestContext.Out.WriteLine("  --- process 0 (swapper) @ base+0x100 ---");
                    TestContext.Out.WriteLine(_att.Cpu.DumpContextBlock(ctxB + 0x100));
                    TestContext.Out.WriteLine("  --- process 1 (domain) @ base+0x200 ---");
                    TestContext.Out.WriteLine(_att.Cpu.DumpContextBlock(ctxB + 0x200));
                }

                // WHERE THE WALK LOOKS vs WHAT SINTRAN STORED - the two halves of T4, side by
                // side in one report so neither can be quoted without the other. [standoff 268]
                // Segment 1 is the one that faults: the domain's entry point 0x08000004 is in it.
                TestContext.Out.WriteLine("  --- capability walk, segment 1 (the faulting one) ---");
                TestContext.Out.WriteLine("  " + _att.Cpu.DumpCapabilityWalk(1));

                // THE DOMAIN'S OWN PCB, at the base the copy path learned while resolving
                // MSWMC. TOS/LL/HL decide whether "ENTS stack overflow" is our start path
                // failing to load limits SINTRAN supplied, or SINTRAN genuinely supplying
                // zeroes - and those two need completely different fixes. [standoff 270a]
                // BOTH processes' tables, resolved from their own context blocks. One table
                // cannot answer a question about two: the swapper works with TOS=0 in its table
                // and the domain has 0x400 in its, and only seeing them together says whether
                // that difference is real. [standoff 273]
                TestContext.Out.WriteLine("  " + _att.Cpu.DumpPcbForContextBlock(ctxB + 0x100));
                TestContext.Out.WriteLine("  " + _att.Cpu.DumpPcbForContextBlock(ctxB + 0x200));

                uint obsDit = St?.Servicer?.ObservedDitBase ?? 0;
                TestContext.Out.WriteLine(obsDit == 0
                    ? "  (ObservedDitBase is 0 - no PCB base was learned, so no PCB to dump)"
                    : "  " + _att.Cpu.DumpPcbTail(obsDit));
            }

            // Every RaiseTrap entry, printed from this helper because its output is visibly
            // present in the run being debugged. [standoff 265]
            var rt = RetroCore.CPU.ND500.CpuND500.RaiseTrapEntryLog;
            TestContext.Out.WriteLine($"----- RaiseTrap entries ({rt.Count}) -----");
            if (rt.Count == 0)
                TestContext.Out.WriteLine("  (RaiseTrap was NEVER entered in this run)");
            else
                for (int ri = 0; ri < rt.Count; ri++)
                    TestContext.Out.WriteLine("  " + rt[ri]);

            var pw = RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchLog;
            TestContext.Out.WriteLine(
                $"----- ND-500 phys watch @0x{RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddr:X8}"
                + $" ({pw.Count} writers) -----");
            if (RetroCore.CPU.ND500.CpuND500.Nd500PhysWatchAddr == 0)
                TestContext.Out.WriteLine("  (WATCH NOT ARMED - that is why this is empty)");
            else if (pw.Count == 0)
                TestContext.Out.WriteLine("  (armed, and NOTHING wrote this cell or its neighbours)");
            else
                for (int pi = 0; pi < pw.Count; pi++)
                    TestContext.Out.WriteLine(pw[pi]);

            var bridgeLog = LiveMonCallLog;
            TestContext.Out.WriteLine(
                $"----- bridge MON-call log, UNCONDITIONAL ({bridgeLog?.Count ?? 0}) -----");
            if (bridgeLog == null)
                TestContext.Out.WriteLine("  (NO BRIDGE ATTACHED - that is why this is empty)");
            else if (bridgeLog.Count == 0)
                TestContext.Out.WriteLine("  (bridge attached, log genuinely EMPTY)");
            else
                for (int bi = 0; bi < bridgeLog.Count; bi++)
                    TestContext.Out.WriteLine("  " + bridgeLog[bi]);

            // END-OF-RUN copy of the microword memory-observer streams (2026-09-08). Until now
            // these two lists were printed ONLY by DumpContextBlockViaWindow at the start-swapper
            // verdict; the "second dump" in every log was the console logger's duplicate of the
            // same text. So every pass AFTER the verdict - the ones that answer 0x437 - was
            // recorded and never shown, and "no write of 0x18 reaches FN" (run650) was an artifact
            // of the print, not of the machine. Print them here, where the bridge log is printed.
            lock (_uwValueWatch)
            {
                TestContext.Out.WriteLine($"----- microword value/dispatch watch, END OF RUN ({_uwValueWatch.Count} rows) -----");
                for (int i = 0; i < _uwValueWatch.Count; i++) TestContext.Out.WriteLine(_uwValueWatch[i]);
            }
            lock (_uwPcWatch)
            {
                // The boundaries counter says whether the P-watch MECHANISM ran at all: 0 rows with
                // 0 boundaries = never armed / wrong thread; 0 rows with many boundaries = the
                // watched code was genuinely not reached. The two must not be confused.
                var uwAd = _hwAtt?.Adapter;
                TestContext.Out.WriteLine($"----- microword fetch-site / P watch, END OF RUN ({_uwPcWatch.Count} rows"
                    + (uwAd != null ? $", {uwAd.MacroPcBoundariesSeen} retirement boundaries seen while armed" : "") + ") -----");
                for (int i = 0; i < _uwPcWatch.Count; i++) TestContext.Out.WriteLine(_uwPcWatch[i]);
            }
            // The CPU's data-address resolve log, END OF RUN (rung 14, 2026-09-09). The only other
            // print of it sits in the start-swapper probe, so every resolution AFTER that verdict
            // (SINTRAN's 31B PHYSWR of process 1's capabilities, the run step's RPHS/WPHS) was
            // captured and never shown - run691 printed 58 boot-era rows and nothing from `run`.
            var resolveCpu = _hwAtt?.Cpu;
            if (resolveCpu != null && Environment.GetEnvironmentVariable("RETROCORE_ND5000_RESOLVELOG") != null)
            {
                TestContext.Out.WriteLine($"----- data-address resolutions, END OF RUN ({resolveCpu.DataResolveLog.Count} rows, P in 0x{resolveCpu.DataResolveLo:X8}..0x{resolveCpu.DataResolveHi:X8}{(resolveCpu.DataResolvePhysOnly ? ", RD,PHYS/WR,PHYS only" : "")}) -----");
                for (int i = 0; i < resolveCpu.DataResolveLog.Count; i++) TestContext.Out.WriteLine("  " + resolveCpu.DataResolveLog[i]);
            }
            // CLOSE THE MICROWORD STATE TRACE, END OF RUN (rung 15, 2026-09-09). The only other
            // close sits in the after-start-swapper context dump, which runs BEFORE a trace armed
            // on a FN write-back or a later context load exists. The writer buffers 64 KB, so an
            // unclosed trace loses its last ~700 lines - and those are the lines the run was made
            // for. run690 (17,301,507 bytes) and run696 (23,265,283 bytes) both ended 3 bytes (the
            // BOM) past a 65,536 multiple: the tail with CLTR_ERR was never written.
            if (_uwTrace != null)
            {
                long lines = _uwTrace.Lines;
                if (resolveCpu != null) resolveCpu.StateTrace = null;
                _uwTrace.Flush();
                _uwTrace.Dispose();
                _uwTrace = null;
                _uwTraceDone = true;
                TestContext.Out.WriteLine($"----- microword state trace CLOSED at END OF RUN: {lines} lines written to "
                    + System.IO.Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? ".", "run-uwtrace-descriptor.log") + " -----");
            }
        }

        private void OnServicerMessage(uint addr, ushort micfu)
        {
            // For the COPY family, log the transfer operands too. Without them the trace shows
            // "PHYSWR @0x428E30" over and over and CANNOT distinguish two completely different
            // situations:
            //   * a multi-block load ADVANCING through the swapper image (addresses climbing) -
            //     normal, SINTRAN is just reusing one message buffer, or
            //   * the SAME block being re-sent forever - a livelock, which is what the repeating
            //     3RMICV/PHYSWR pattern during start-swapper looks like.
            // Fields per PerformOctobusBlockCopy: addrA hi/lo @+14/+16 (ND-500 target side),
            // addrB hi/lo @+18/+20 (buffer side), NRBYT @+22 (byte count).
            string extra = "";
            if (micfu == 0x18 || micfu == 0x19 || micfu == 0x0A || micfu == 0x11 || micfu == 0x1D)
            {
                try
                {
                    var st = St;
                    if (st != null)
                    {
                        uint aAddr = ((uint)st.ReadNd100Word(addr + 14) << 16) | st.ReadNd100Word(addr + 16);
                        uint bAddr = ((uint)st.ReadNd100Word(addr + 18) << 16) | st.ReadNd100Word(addr + 20);
                        ushort n = st.ReadNd100Word(addr + 22);

                        // Log the DATA as well as the addresses. Addresses alone cannot identify
                        // what block SINTRAN is touching; recognisable values (an entry point, a
                        // PSTP, a page number) name it immediately. MessageProcessed fires AFTER
                        // the copy, so for a WRITE the source still holds the value and for a READ
                        // the destination now holds it - either way both ends are readable.
                        // Operands are ND-500-side byte offsets; absolute = Nd500AddressBase + off,
                        // and for the octobus station Nd500AddressBase IS the MPM window start.
                        // Operands ONLY. Do NOT read the copied DATA from here: two attempts to
                        // reach back into MPM from this callback crashed the test host, while
                        // address-only logging has always been stable. The payload is captured
                        // inside the copy itself and reported from Servicer.CopyLog.
                        // MSWMC (word 12 / byte 24) TOO - it is the whole open question for
                        // PHYSRD/PHYSWR. The CLASSIC ND-500 arm reads MSWMC as a PHYSICAL SEGMENT
                        // and N500A/N500A_LO (the very words this callback prints as addrA) as an
                        // OFFSET INSIDE it, walking the PST to a destination. The octobus arm takes
                        // addrA as a raw physical byte address and never looks at MSWMC. Both read
                        // the same fields, so the trace cannot tell the two readings apart - and
                        // if MSWMC is non-zero here, one of them is discarding a segment number.
                        // [standoff 268 / T4]
                        ushort mswmc = st.ReadNd100Word(addr + 24);
                        ushort mcno = st.ReadNd100Word(addr + 22);
                        extra = $"  addrA=0x{aAddr:X8} addrB=0x{bAddr:X8} nrbyt={n}"
                              + $" MSWMC={mswmc} MCNO={mcno}";
                    }
                }
                catch { extra = "  (operand read failed)"; }
            }

            lock (_consoleLock)
                _servicerMsgs.AppendLine($"MICFU=0x{micfu:X2} {Nd500MicrocodeServicer.MicfuName(micfu)} @0x{addr:X8}{extra}");
        }

        /// <summary>
        /// Records every mailbox message in ARRIVAL ORDER, including micro-functions whose case
        /// returns early and which therefore never reach <c>OnServicerMessage</c>.
        /// </summary>
        /// <param name="msgBase">Message base address in ND-100 space.</param>
        /// <param name="micfu">The micro-function code carried by the message.</param>
        /// <remarks>
        /// Deliberately minimal - no operand reads. The existing served-path callback does that
        /// work and is the right place for it; reaching into MPM from a servicer callback has
        /// crashed the test host before (see the note in <c>OnServicerMessage</c>). This one exists
        /// purely so the ORDER of 3START against the DIT writes is recoverable.
        /// </remarks>
        private void OnServicerMessageObserved(uint msgBase, ushort micfu)
        {
            lock (_consoleLock)
                _servicerAllMsgs.AppendLine(
                    $"[{_currentCmdLabel,-22}] MICFU=0x{micfu:X2} "
                    + $"{Nd500MicrocodeServicer.MicfuName(micfu)} @0x{msgBase:X8}");
        }

        /// <summary>
        /// The monitor command currently outstanding, stamped onto every observed mailbox message.
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS. The arrival-order log answered "in what order" but not "belonging to
        /// WHICH command", and the second question is the one that matters for a stall: a command
        /// that hangs having sent the ND-5000 NOTHING is stuck on the ND-100 side, before the
        /// transport, and no amount of CPU-side or mailbox-side instrumentation can reach it.
        ///
        /// Deriving it from the per-MICFU census instead does not work, because the census is only
        /// printed at two points in the run - so the delta across `place-domain` had to be inferred
        /// from the interleaving of the watchdog messages, which is exactly the kind of reading
        /// that has been wrong here before. A label costs one field and removes the inference.
        /// </remarks>
        private volatile string _currentCmdLabel = "boot";

        /// <summary>
        /// Arrival-ordered log of EVERY mailbox message, served or not.
        /// </summary>
        private readonly StringBuilder _servicerAllMsgs = new StringBuilder();

        private string ServicerAllMsgsText() { lock (_consoleLock) return _servicerAllMsgs.ToString(); }

        private string ServicerMsgsText() { lock (_consoleLock) return _servicerMsgs.ToString(); }
        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        // ── machine driver (identical shape to the 3022 harness) ──
        /// <summary>Longest single Pump() call seen, in ms, and where the ND-100 was when it started.</summary>
        private long _worstPumpMs;
        private ushort _worstPumpPc;
        private byte _worstPumpPil;

        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;

            // TIME THE PUMP ITSELF. Every wait in this harness has the shape
            //     while (sw.ElapsedMilliseconds < timeoutMs) { Pump(); ... }
            // so the deadline is only ever evaluated BETWEEN Pump calls. If _machine.Run blocks,
            // the loop never gets back to the comparison and the timeout CANNOT FIRE - which is
            // exactly how a 300 s cap on `start-swapper` turned into a 70-minute hang on
            // 2026-08-30. A timeout that cannot be evaluated is not a timeout.
            //
            // Recording the worst single call turns "the command hung" into "the command hung
            // INSIDE ONE Run call, which started at PC=x pil=y" - a different bug with a
            // different fix from "the guest is looping and Run keeps returning".
            ushort pcAtEntry = RetroCore.CPU.ND100.CpuND100.DiagCurrentPC;
            byte pilAtEntry = RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL;
            var pumpSw = System.Diagnostics.Stopwatch.StartNew();
            _machine.Run(pc, BatchCycles);
            long ms = pumpSw.ElapsedMilliseconds;
            if (ms > _worstPumpMs)
            {
                _worstPumpMs = ms;
                _worstPumpPc = pcAtEntry;
                _worstPumpPil = pilAtEntry;
            }
        }

        // ── wall-clock timeout scaling ────────────────────────────────────────
        // EVERY timeout in this harness is HOST wall-clock (Stopwatch), not an
        // ND-100 instruction count. That means "STALL" conflates two completely
        // different things: (a) SINTRAN never produced the text, and (b) SINTRAN
        // would have produced it but the emulator did not get there within N host
        // seconds. Boot alone costs ~58 s of wall clock, so a 30 s command window
        // is not obviously generous. Set RETROCORE_HARNESS_TIMEOUT_SCALE=<factor>
        // to multiply every window (default 1 = behaviour unchanged); a run that
        // passes at scale 4 but stalls at scale 1 is SLOW, not DEAD, and that is a
        // measurement we cannot make with the literals frozen. [diag 2026-07-29]
        private static readonly double TimeoutScale = ReadTimeoutScale();

        private static double ReadTimeoutScale()
        {
            string raw = Environment.GetEnvironmentVariable("RETROCORE_HARNESS_TIMEOUT_SCALE");
            double v;
            if (!string.IsNullOrEmpty(raw)
                && double.TryParse(raw, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out v)
                && v > 0.0)
                return v;
            return 1.0;
        }

        /// <summary>Apply the wall-clock scale factor to one timeout window.</summary>
        private static int Scaled(int timeoutMs)
        {
            double scaled = timeoutMs * TimeoutScale;
            return scaled >= int.MaxValue ? int.MaxValue : (int)scaled;
        }

        private bool RunUntil(string marker, int timeoutMs)
        {
            timeoutMs = Scaled(timeoutMs);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                if (ConsoleText().Contains(marker)) return true;
                Thread.Sleep(1);
            }
            return false;
        }

        /// <summary>
        /// Where the ND-100 was seen executing while a monitor command was outstanding, keyed by
        /// (PC, PIL) and counted.
        /// </summary>
        /// <remarks>
        /// A hung monitor command is a SINTRAN routine that never returns, and the only question
        /// worth asking is WHICH one. `MP-P2-N500.NPL`'s MSWSTART handler answers its caller at
        /// 133747 after six calls (SLOCK, XTER500, ITO500XQ, SUNLOCK, XACTRDY, LOWACT500), so a
        /// command that never returns is stuck in one of them - and one PC histogram names it
        /// outright. Two hypotheses were spent guessing between those six before this existed.
        /// [standoff sections 60/61/62]
        /// </remarks>
        private readonly System.Collections.Generic.Dictionary<uint, int> _hangPcSamples =
            new System.Collections.Generic.Dictionary<uint, int>();

        /// <summary>
        /// ND-5000 program-counter histogram while a step is outstanding - the A2 counterpart of
        /// <see cref="_hangPcSamples"/>, keyed on PC alone (the ND-5000 has no PIL).
        /// </summary>
        /// <remarks>
        /// Added 2026-09-04. The harness sampled the ND-100 during a stall and never the ND-5000,
        /// which is the processor whose program the run is judging. Without these samples a stalled
        /// run cannot distinguish a CPU doing work, a CPU parked, and a CPU livelocked - and every
        /// "the program never completed" verdict in BUGS.md was recorded without that distinction.
        /// </remarks>
        private readonly System.Collections.Generic.Dictionary<uint, int> _hangNd5000PcSamples =
            new System.Collections.Generic.Dictionary<uint, int>();

        /// <summary>
        /// ND-5000 stop-mode tally over the same samples as <see cref="_hangNd5000PcSamples"/>.
        /// </summary>
        /// <remarks>
        /// Counted separately because one distinct PC means different things in different stop
        /// modes: parked in WAIT it is the expected idle picture, in NONE it is a livelock.
        /// </remarks>
        private readonly System.Collections.Generic.Dictionary<string, int> _hangNd5000StopModes =
            new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>
        /// A2: report what the ND-5000 was doing while a step was outstanding - park, livelock or
        /// work - from the samples collected in <see cref="RunUntilAny(int,int,bool,string[])"/>.
        /// </summary>
        /// <param name="cmd">
        /// The command whose window these samples were taken in, quoted in the heading.
        /// </param>
        /// <param name="completed">
        /// True when the step finished; the completed case is the CONTROL, printed so the stalled
        /// one has something to be compared against rather than read alone.
        /// </param>
        /// <remarks>
        /// <para>
        /// The verdict this answers is stated as a VERDICT line, because the three outcomes are what
        /// the numbers are FOR and leaving the reader to derive them is how the ND-100 histogram got
        /// mis-read once already:
        /// </para>
        ///  - one distinct PC in stop mode WAIT - PARKED, waiting for a doorbell. Normal between
        ///    monitor calls; a whole window of it means nothing ever woke it.
        ///  - one distinct PC in any other stop mode - LIVELOCKED on a single instruction.
        ///  - a handful of distinct PCs over a narrow span - LIVELOCKED in a small loop.
        ///  - many distinct PCs over a wide span - genuinely EXECUTING, and a stall here is a
        ///    throughput question (see the A1 COST stamp on the monitor-call trail), not a hang.
        /// <para>
        /// NO SAMPLES is reported as a fact about the sampler, never about the machine - the same
        /// rule the ND-100 block follows, and the reason the census that printed a confident zero
        /// on this lane for weeks was worse than one that printed nothing.
        /// </para>
        /// </remarks>
        private void DumpNd5000StallPicture(string cmd, bool completed)
        {
            string state = completed ? "COMPLETED - control case" : "STALLED";

            if (_hangNd5000PcSamples.Count == 0)
            {
                TestContext.Out.WriteLine(
                    $"----- ND-5000 PC while `{cmd}` was outstanding [{state}]: NO SAMPLES COLLECTED "
                    + "(the sampler did not run, or no ND-5000 was attached - this says nothing "
                    + "about the machine) -----");
                return;
            }

            var keys = new System.Collections.Generic.List<uint>(_hangNd5000PcSamples.Keys);
            keys.Sort((a, b) => _hangNd5000PcSamples[b].CompareTo(_hangNd5000PcSamples[a]));

            int total = 0;
            uint lo = uint.MaxValue;
            uint hi = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                total += _hangNd5000PcSamples[keys[i]];
                if (keys[i] < lo) lo = keys[i];
                if (keys[i] > hi) hi = keys[i];
            }

            // The dominant stop mode over the window, needed to tell a legitimate park from a
            // livelock when the PC count is 1.
            string topMode = "(none)";
            int topModeHits = 0;
            foreach (var kv in _hangNd5000StopModes)
            {
                if (kv.Value > topModeHits) { topModeHits = kv.Value; topMode = kv.Key; }
            }

            int show = completed ? 3 : 12;
            TestContext.Out.WriteLine(
                $"----- ND-5000 PC while `{cmd}` was outstanding [{state}]: {total} samples, "
                + $"{keys.Count} distinct PC, span 0x{lo:X8}..0x{hi:X8} (0x{hi - lo:X} bytes) "
                + $"- top {show} -----");

            for (int i = 0; i < keys.Count && i < show; i++)
            {
                TestContext.Out.WriteLine(
                    $"    PC=0x{keys[i]:X8}  x{_hangNd5000PcSamples[keys[i]]}");
            }

            var modes = new System.Text.StringBuilder();
            foreach (var kv in _hangNd5000StopModes)
            {
                if (modes.Length > 0) modes.Append(' ');
                modes.Append($"{kv.Key}:{kv.Value}");
            }
            TestContext.Out.WriteLine($"    stop modes over the same samples: {modes}");

            // THE VERDICT, stated rather than left to be derived.
            //
            // STOP MODE IS TESTED BEFORE PC COUNT, and that ordering is the whole correctness of
            // this method. [corrected 2026-09-04, on this instrument's FIRST run]
            //
            // The first version keyed the "parked" case on `keys.Count == 1` and reached the PC
            // count first. Its first real run reported "EXECUTING - 26 distinct PCs" for a window
            // in which the stop-mode tally was WAIT:12891 NONE:9 - the CPU was parked for 99.93% of
            // the window and ran in 9 samples out of 12900. The 26 PCs were real but they were the
            // few instants between parks, and a verdict keyed on counting them said the opposite of
            // what the machine did.
            //
            // A CPU parked in WAIT can show any number of distinct PCs, because the sampler catches
            // the brief runs between parks. So the PC count cannot answer "was it working" at all
            // until the parked fraction has been taken out - it can only describe the running part.
            int waitSamples;
            _hangNd5000StopModes.TryGetValue("WAIT", out waitSamples);
            double waitFraction = total > 0 ? (double)waitSamples / total : 0.0;

            string verdict;
            if (waitFraction >= 0.90)
            {
                verdict = $"PARKED for {waitFraction * 100.0:F2}% of the window (WAIT in {waitSamples} "
                          + $"of {total} samples). The CPU was NOT computing - it was waiting to be "
                          + "given work. A stall here is NOT ND-5000 throughput; it is whatever fails "
                          + "to wake it. The "
                          + $"{keys.Count} distinct PCs are the brief runs BETWEEN parks, not evidence "
                          + "of work.";
            }
            else if (keys.Count == 1)
            {
                verdict = $"LIVELOCKED on ONE instruction - one PC, dominant stop mode {topMode}, "
                          + $"parked only {waitFraction * 100.0:F2}% of the window. Running and "
                          + "getting nowhere.";
            }
            else if (keys.Count <= 8 && (hi - lo) <= 0x100)
            {
                verdict = $"LIVELOCKED in a small loop - {keys.Count} PCs inside 0x{hi - lo:X} bytes, "
                          + $"parked only {waitFraction * 100.0:F2}% of the window. Executing but not "
                          + "advancing.";
            }
            else
            {
                verdict = $"EXECUTING - {keys.Count} distinct PCs over 0x{hi - lo:X} bytes, parked "
                          + $"{waitFraction * 100.0:F2}% of the window. The CPU is doing real work, so "
                          + "a stall here is a THROUGHPUT question: read the COST stamp "
                          + "(nd100Instrs/hostMs) on the monitor-call trail, not this.";
            }
            TestContext.Out.WriteLine($"    VERDICT: {verdict}");
        }

        /// <summary>
        /// Like <see cref="RunUntilAny(int,int,string[])"/> but the window is a HARD wall-clock
        /// ceiling: it is NOT multiplied by <c>RETROCORE_HARNESS_TIMEOUT_SCALE</c>.
        /// </summary>
        /// <remarks>
        /// For commands where a long wait is never legitimate, so "give it more time" cannot be the
        /// answer. Still subject to the structural limit that the deadline is only evaluated
        /// between <c>Pump()</c> calls - see the timing in <c>Pump</c>.
        /// </remarks>
        private int RunUntilAnyUnscaled(int fromOffset, int timeoutMs, params string[] markers)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();

                // SAMPLE THE ND-100 PC. This was missing when the method was first written, which
                // silently disabled the hang sampler for the ONE command it exists to diagnose -
                // the evidence dump came back "NO SAMPLES" for start-swapper. An instrument routed
                // around is worse than one that was never built, because its silence reads as a
                // fact about the machine. [fixed 2026-08-30]
                if (_machine != null)
                {
                    uint key = ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL << 16)
                             | (uint)(RetroCore.CPU.ND100.CpuND100.DiagCurrentPC & 0xFFFF);
                    int seen;
                    _hangPcSamples.TryGetValue(key, out seen);
                    _hangPcSamples[key] = seen + 1;
                }

                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i])) return i;
                }
                Thread.Sleep(1);
            }
            return -1;
        }

        private int RunUntilAny(int fromOffset, int timeoutMs, params string[] markers)
        {
            return RunUntilAny(fromOffset, timeoutMs, false, markers);
        }

        private int RunUntilAny(int fromOffset, int timeoutMs, bool samplePc, params string[] markers)
        {
            timeoutMs = Scaled(timeoutMs);   // see TimeoutScale: host wall-clock, not instructions
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();

                if (samplePc && _machine != null)
                {
                    // Key = PIL in the high half, PC in the low half, so one dictionary carries both
                    // and the dump can split them without a second structure.
                    var c = _machine.Dbg_Cpu;
                    if (c != null)
                    {
                        uint key = ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL << 16) | (uint)(RetroCore.CPU.ND100.CpuND100.DiagCurrentPC & 0xFFFF);
                        int seen;
                        _hangPcSamples.TryGetValue(key, out seen);
                        _hangPcSamples[key] = seen + 1;
                    }

                    // A2 [2026-09-04]: SAMPLE THE ND-5000 TOO. Until now this loop sampled only the
                    // ND-100 - the machine we are NOT judging. The verdict every DOM run produces is
                    // about the ND-5000 program, and with no sample of it "the ND-5000 is computing",
                    // "it is parked in WAIT" and "it is livelocked on a handful of instructions" are
                    // the same observation: silence.
                    //
                    // Three numbers separate them, and the dump derives all three from this one
                    // dictionary plus the stop-mode tally: ONE distinct PC is a park, a SMALL set is a
                    // livelock, a WIDE range is work. The stop mode is counted alongside because a CPU
                    // parked in WAIT has a legitimate reason to show one PC, and that is a different
                    // finding from a CPU in NONE that shows one PC.
                    var n5 = _att?.Cpu?.CpuRegisters;
                    if (n5 != null)
                    {
                        uint pc5 = n5.PC;
                        int seen5;
                        _hangNd5000PcSamples.TryGetValue(pc5, out seen5);
                        _hangNd5000PcSamples[pc5] = seen5 + 1;

                        string sm = _att!.Cpu.StopMode.ToString();
                        int seenSm;
                        _hangNd5000StopModes.TryGetValue(sm, out seenSm);
                        _hangNd5000StopModes[sm] = seenSm + 1;
                    }
                }
                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i])) return i;
                }
                Thread.Sleep(1);
            }
            return -1;
        }

        private void RunFor(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { Pump(); Thread.Sleep(1); }
        }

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

        /// <summary>Snapshot the ND-5000 / octobus side so we can see whether a command actually
        /// activated the SAMSON CPU (PC / stop-mode change) vs the octobus messages going
        /// unanswered. Octobus +2 status bit3 (0x08) = ND-100 RX FIFO has data (a GIVEINT
        /// or reply frame waiting).</summary>
        /// <summary>
        /// Address of the swapper's physical-list head in its DATA segment ($1000461024 in
        /// swapper-k01-pseg.asm), and the first successful dump of that list.
        /// </summary>
        /// <remarks>
        /// Captured STICKILY, at the first sample where PS is non-zero, because the finally
        /// block runs after the process context has been cleared - PS reads 0 there and the
        /// capability walk cannot resolve anything, which looks exactly like "unmapped".
        /// </remarks>
        /// <summary>
        /// Base of the swapper's globals block. 0x2620C holds the BASE POINTER of the structure
        /// the startup scan walks; 0x26214 and 0x26218 are addresses DERIVED from it.
        /// </summary>
        /// <remarks>
        /// swapper-k01-pseg.asm, initialiser at 1000103415:
        ///   w move b.24,$1000461014   ; 0x2620C := the incoming base pointer
        ///   r := $1000461014          ; r := that base
        ///   dmof
        ///   w1 laddr r.44             ; ADDRESS of base+0o44
        ///   w1 =: $1000461024         ; 0x26214 := it
        ///   ... same again with r.50 -> 0x26218
        /// So a head of 0x24 (= 0 + 0o44) and 0x28 (= 0 + 0o50) means the BASE IS ZERO, and the
        /// real defect is one level up - whoever calls that initialiser passed nothing.
        /// Dumping the base itself turns that from inference into observation.
        /// </remarks>
        private const uint SwapperGlobalsVa = 0x0802620C;
        private const uint SwapperListHeadVa = 0x08026214;

        /// <summary>
        /// The swapper's "count of valid Table-A slots" - the bound in the workers' `[7 .. bound]`
        /// id range test. If this reads 0, EVERY id fails and every worker rejects.
        /// </summary>
        /// <remarks>
        /// Carve: `swapper-k01-handlers.md` calls it `[0x128E4]` / `$1000224344`.
        /// <para>
        /// ADDRESS SETTLED 2026-09-07 against an independent anchor, because that carve is
        /// self-inconsistent: it writes the list head as BOTH `$1000224730` and `(0x080249D8)`,
        /// and `0o224730` is `0x129D8`, not `0x249D8`. The tie-breaker is the stats block, which
        /// the carve calls `$1000461014` (~`0x2620C`) and which this harness already resolved
        /// independently as <see cref="SwapperGlobalsVa"/> = `0x0802620C`. `0o461014` IS `0x2620C`
        /// exactly, so the octal-offset convention holds and the parenthetical is the wrong half.
        /// `0o224344` = `0x128E4`.
        /// </para>
        /// </remarks>
        private const uint SwapperTableABoundVa = 0x080128E4;

        /// <summary>
        /// The upper bound the swapper compares a physical-segment NUMBER against before it
        /// answers <c>2067B EILPHSNO</c> "illegal physical segment number".
        /// </summary>
        /// <remarks>
        /// <para><b>Carved from the swapper itself, not guessed</b></para>
        /// <c>swapper-k01-pseg.asm</c>, the validator entered at <c>1000006134</c>:
        /// <code>
        /// 1000006134  ents  $70
        /// 1000006142  r  := b.24                        the argument record
        /// 1000006144  h1 := r.20                        the SEGMENT NUMBER out of it
        /// 1000006150  w1 comp $7
        /// 1000006152  if &lt; go $16                       0..6 skip the range test
        /// 1000006154  h wconv $1000224124,r2            r2 := THE BOUND
        /// 1000006164  w1 comp r2
        /// 1000006166  if &lt;= go $7                       in range - carry on
        /// 1000006170  w1 := $2067                       ELSE illegal physical segment number
        /// 1000006174  retk
        /// </code>
        /// <c>0o1000224124</c> is <c>0x08012854</c> (octal offset 0o224124 = 0x12854) - NOT
        /// 0x08022124, which this constant carried until 2026-09-08 and which read 0 on both rounds
        /// because it is an unrelated cell. The real cell is a HALFWORD (<c>h wconv</c>); the macro
        /// montrail prints it as <c>ID-BOUND[0x08012854]</c> and it is 6 before fn 5, 480 after, on
        /// both rounds (run644/645). Ten sites in the swapper load <c>$2067</c>; this is the first
        /// and the only one that is a plain range test against a stored bound.
        /// <para><b>Why it is worth a probe</b></para>
        /// run609/run611 (microword) and run610 (macro) send the swapper the SAME request - the
        /// parameter words are identical - and get <c>0437</c> against <c>0003</c> back. A bound
        /// that reads differently between the rounds would explain that exactly; a bound that reads
        /// the same eliminates this site and leaves the other nine.
        /// </remarks>
        private const uint SwapperPhysSegBoundVa = 0x08012854;

        private string? _swapperListSnapshot;

        /// <summary>
        /// Runs one diagnostic and prints it, turning ANY exception into a printed line instead of
        /// a failed run. Use this for every dump added to this harness.
        /// </summary>
        /// <param name="what">
        /// Name of the diagnostic, used in the heading and in the failure line.
        /// </param>
        /// <param name="body">
        /// The diagnostic itself. It may throw; that is the point.
        /// </param>
        /// <remarks>
        /// <para><b>Why this exists, and why it is a HELPER rather than a rule</b></para>
        /// A throwing diagnostic has now destroyed a long ladder run FOUR times here - three
        /// round-specific-handle NREs, then an out-of-range read in a probe I added myself, which
        /// cost a 15-minute run six hours after I had written down the rule "a diagnostic must never
        /// be able to fail the run it is diagnosing".
        /// <para>
        /// That is the lesson: a recommendation in a document is a memory test, and memory loses
        /// within a day. The control has to be code that makes the wrong thing awkward to write. So
        /// new dumps go through here, and the cost of forgetting is a printed line rather than
        /// twenty minutes of emulation.
        /// </para>
        /// </remarks>
        private static void SafeDump(string what, System.Action body)
        {
            try
            {
                body();
            }
            catch (System.Exception ex)
            {
                TestContext.Out.WriteLine(
                    $"----- [DIAG FAILED: {what}] {ex.GetType().Name} - {ex.Message} -----");
                TestContext.Out.WriteLine(
                    "  (the run continues - a diagnostic must never fail the run it is diagnosing)");
            }
        }

        /// <summary>
        /// Reads one 32-bit swapper word on EITHER round, so a swapper observation is not silently
        /// macro-only.
        /// </summary>
        /// <param name="va">Swapper virtual address (segment-1 based).</param>
        /// <param name="value">The word read.</param>
        /// <returns>True if a round could supply it.</returns>
        /// <remarks>
        /// This exists because every swapper dump in this file is a <c>CpuND500</c> method and
        /// prints "n/a" on the hardware round - the round-specific-handle limitation that has now
        /// blinded diagnostics nine times. On the microword round program-MMS is not enabled
        /// (<c>PSTP=0</c>), so <c>TranslateData</c> returns the address unchanged and the swapper's
        /// own accesses go straight to that address in guest memory; reading it directly therefore
        /// sees exactly what the swapper sees. On the macro round the address is translated first,
        /// because there the MMU is live.
        /// </remarks>
        /// <remarks>
        /// EVERYTHING HERE IS INSIDE try/catch ON PURPOSE (2026-09-07). The first version was not,
        /// and an <c>IndexOutOfRangeException</c> from a single out-of-range read KILLED A 15-MINUTE
        /// LADDER RUN - the exact failure this project has now hit four times, and the one
        /// `docs\AI-FRICTION-AND-CODEBASE-IMPROVEMENTS-2026-09-07.md` R2 was written about hours
        /// earlier: a diagnostic must never be able to fail the run it is diagnosing. A probe that
        /// cannot answer must say so and let the run continue.
        /// </remarks>
        private bool TryReadSwapperWord(uint va, out uint value, out string note)
        {
            value = 0;
            note = string.Empty;

            try
            {
                // Macro round: translate, because the MMU is live there.
                if (_att?.Cpu != null)
                {
                    if (!_att.Cpu.TryTranslateDataForInspection(va, out uint pa))
                    {
                        note = "macro round: the address does not translate";
                        return false;
                    }
                    value = _att.Cpu.ReadPhysicalWord32ForInspection(pa);
                    return true;
                }

                // MICROWORD ROUND: TRANSLATE, exactly as the CPU does.
                //
                // CORRECTED 2026-09-07 after run605/run606. This used to read `va` RAW off
                // cpu.Memory on the theory that program-MMS is off so the address passes through.
                // That was wrong at the root: the CPU's memory is the MPM window mapped
                // ZERO-BASED (reachable 0x00000000..~0x00440000, nothing at or above 0x00800000 -
                // measured), so a segment address like 0x08008255 is in neither the window nor the
                // small local array, and the raw read THREW. The swapper's own accesses work
                // because ReadProgram enables program-MMS and translates into that window first.
                var cpu = _hwAtt?.Cpu;
                if (cpu?.Memory == null)
                {
                    note = "no CPU memory on either round";
                    return false;
                }

                if (!cpu.TryTranslateForInspection(va, isInstruction: false, out uint hwPa))
                {
                    note = "microword round: address does not translate (program-MMS off, or the "
                         + "walk faulted) - NOT evidence about the contents";
                    return false;
                }

                value = cpu.Memory.Read(hwPa, 4);
                return true;
            }
            catch (System.Exception ex)
            {
                note = $"read threw: {ex.GetType().Name} - {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// Prints the swapper's Table-A slot bound, on whichever round is live.
        /// </summary>
        /// <param name="where">Ladder step label, so the value can be tracked across the run.</param>
        private void DumpSwapperTableABound(string where)
        {
            if (!TryReadSwapperWord(SwapperTableABoundVa, out uint bound, out string note))
            {
                TestContext.Out.WriteLine(
                    $"----- swapper Table-A bound [0x128E4] ({where}): NOT READ - {note} -----");

                // MAP WHAT IS ACTUALLY REACHABLE, so "could not read" becomes a measurement.
                //
                // MEASURED 2026-09-07 (run605): the WHOLE 0x08000000 range is unreachable in this
                // memory object - including 0x08008000, even though the swapper's PC sits at
                // 0x08008255. So `_hwAtt.Cpu.Memory` (an MpmBackedMicroMemory window) does NOT
                // contain the swapper's address space at all, and "read it as it lies while
                // program-MMS is off" was wrong at the root rather than at the offset. This sweep
                // therefore starts at 0 and covers the MPM window, to find where the window IS.
                // MEASURED in run606: reachable 0x00000000..0x00440000, UNREACHABLE from 0x00800000
                // up - the MPM window is mapped ZERO-BASED in the microword CPU's view, which is
                // why an untranslated 0x08... address hits nothing. Kept short now that the shape
                // is known; the useful probes are the segment addresses, which should now resolve
                // THROUGH translation or report honestly that they do not.
                uint[] probes =
                {
                    0x00000000, 0x00008900, 0x00440000,
                    0x08000000, 0x08008000, 0x080128E4,
                };
                for (int pi = 0; pi < probes.Length; pi++)
                {
                    if (TryReadSwapperWord(probes[pi], out uint v, out string n2))
                        TestContext.Out.WriteLine($"    reachable 0x{probes[pi]:X8} = 0x{v:X8}");
                    else
                        TestContext.Out.WriteLine($"    UNREACHABLE 0x{probes[pi]:X8} - {n2}");
                }
                return;
            }

            TestContext.Out.WriteLine(
                $"----- swapper Table-A bound [0x128E4] ({where}) = 0x{bound:X8} ({bound}) -----");
            TestContext.Out.WriteLine(
                bound == 0
                    ? "  ZERO - every id fails the workers' [7 .. bound] range test, so every worker "
                      + "rejects. That would present exactly as NO FREE PHYSICAL SEGMENT."
                    : "  non-zero - the range test can pass, so a 2067B reject is NOT explained by "
                      + "this bound being unset. Look elsewhere.");
        }

        /// <summary>
        /// Print the bound the swapper's own validator compares a physical-segment number against
        /// before answering <c>2067B</c>.
        /// </summary>
        /// <remarks>
        /// See <see cref="SwapperPhysSegBoundVa"/> for the carved validator this reads. Run it on
        /// BOTH rounds: the two rounds send the swapper an identical request and get different
        /// answers, so any value that differs between them is a candidate cause and any value that
        /// matches eliminates this site.
        /// </remarks>
        /// <param name="where">Ladder step label, so the value can be tracked across the run.</param>
        private void DumpSwapperPhysSegBound(string where)
        {
            if (!TryReadSwapperWord(SwapperPhysSegBoundVa, out uint bound, out string note))
            {
                TestContext.Out.WriteLine(
                    $"----- swapper phys-seg NUMBER bound hw[0x08012854] ({where}): NOT READ - {note}"
                    + " - this is about the reader, NOT about the contents -----");
                return;
            }
            // The word read is big-endian; the bound is its HIGH halfword (the cell is at a
            // 4-aligned address and the swapper reads it with `h wconv`).
            uint boundHw = (bound >> 16) & 0xFFFF;
            TestContext.Out.WriteLine(
                $"----- swapper phys-seg NUMBER bound hw[0x08012854] ({where}) = 0x{boundHw:X4} ({boundHw})"
                + " | swapper 1000006154-1000006170: a number above this, and not below 7, answers"
                + " 2067B EILPHSNO -----");
        }

        private void CaptureSwapperListOnce()
        {
            if (_swapperListSnapshot != null || _att?.Cpu == null || _att.Cpu.regs.PS == 0)
                return;

            var sb = new StringBuilder();
            sb.AppendLine($"captured with PS={_att.Cpu.regs.PS} CED={_att.Cpu.regs.CED}");
            sb.AppendLine("globals 0x2620C (base) .. 0x26220:");
            sb.AppendLine(_att.Cpu.DumpVirtualWords(SwapperGlobalsVa, 6));
            if (_att.Cpu.TryTranslateDataForInspection(SwapperListHeadVa, out uint headPa))
            {
                uint head = _att.Cpu.ReadPhysicalWord32ForInspection(headPa);
                sb.AppendLine($"head word = 0x{head:X8}");
                sb.AppendLine(_att.Cpu.DumpPhysicalList(head));
            }
            // The structure the caller reads its base pointer OUT OF. Decoded from the raw
            // bytes (the listing is unreliable here): at 0o77767 "030 105" is r:= b.24, which
            // sets R = 0x080240BC, and at 0o77771 "014 242" is w1 := r.210 - address code 242
            // is RECORD SHORT, ea = (R) + d*4 with d = 242B-200B = 34, so offset 136 = 0o210
            // (ND-05.009.4, RECORD addressing table). That makes the base pointer come from
            // VA 0x080240BC + 136 = 0x08024144, and W1 reads 0 there.
            // 0x240BC is the swapper's message-buffer record base (swapper-k01.dseg.md), and
            // SINTRAN's answer to the first MON 377B wrote only 0x240B0 and 0x240B4 - so this
            // window shows whether anything ever populated the rest.
            sb.AppendLine("message-buffer record 0x080240B0 .. 0x0802414C (r.210 = 0x08024144):");
            sb.AppendLine(_att.Cpu.DumpVirtualWords(0x080240B0, 40));

            // Raw CODE bytes around the call that hands the globals initialiser its base
            // pointer. The disassembly listing is known wrong in this stretch (its LOOPI length
            // is 3 bytes too long - see DISASSEMBLY-DEFECT-LOOPI-LENGTH-2026-07-28.md), so the
            // bytes are the only trustworthy source for what the caller actually does.
            // 0x08007FDC = 0o77734 is the loop target the CPU really branches to; the call is
            // at 0x08007FFF = 0o77777.
            sb.AppendLine("raw code bytes 0x08007FD0..0x08008010 (octal):");
            sb.AppendLine(_att.Cpu.DumpCodeBytesOctal(0x08007FD0, 0x41));

            // RIOM PARAMETER BLOCK (2026-07-29). The swapper's one RIOM is
            //   1000101356: h riom $1000440264,$1000440274,$1000440074+
            // i.e. source-pointer CELL 0x080240B4, destination 0x080240BC, and a COUNT TABLE at
            // 0x0802403C INDEXED by the value loaded one instruction earlier from 0x080240B8
            // (1000101350: w1 := $1000440270). We measured that transfer as only 15 halfwords
            // (30 bytes), yet the base pointer the swapper later reads sits at destination+136 -
            // far outside what was copied. So the count matters: if the type word at 0x240B8 is
            // wrong, the table yields a too-small count and the record stays half empty.
            // Dump the pointer, the type, and the whole table so the count can be checked against
            // the type rather than inferred.
            sb.AppendLine("RIOM params: srcPtr@0x080240B4, type@0x080240B8, dest 0x080240BC");
            sb.AppendLine(_att.Cpu.DumpVirtualWords(0x080240B4, 4));
            sb.AppendLine("RIOM count table 0x0802403C (indexed by the type word, 0..28):");
            sb.AppendLine(_att.Cpu.DumpVirtualWords(0x0802403C, 30));

            _swapperListSnapshot = sb.ToString();
        }

        /// <summary>
        /// Arm the ND-100 PC hit counter on every call site of SINTRAN's <c>5ACTSWAPPER</c>,
        /// plus the routine itself and both of its outcomes.
        /// </summary>
        /// <remarks>
        /// <para><b>Why the CALL SITES and not just the routine</b></para>
        /// The octobus lane's swapper is never handed work: measured 2026-08-29, the classic lane
        /// answers with SWPFU=SWACTIVE 80 times (SWACTIVE is written BY THE ND-100 in 5ACTSWAPPER,
        /// MP-P2-N500.NPL:145011) and this lane answers with it zero times. That says the handover
        /// never happens, but not WHERE it stops. Counting only the routine cannot tell "a caller is
        /// never reached" from "the routine ran and declined" - those are different bugs that look
        /// the same in a single number, so each call site gets its own counter.
        /// <para><b>The seven addresses, all octal, all from MP-P2-N500.NPL</b></para>
        /// Four callers:
        ///  - <c>134154</c> the MSWSWAIT tail - restart-swapper-and-wait after an allocate-page.
        ///  - <c>135367</c> TRAPDECODER, trap 46 (page fault), gated on 5INITFLAG/SYSINITFLAG.
        ///  - <c>136037</c> the SWPD4 FIFO drain, behind the swapper's own completion.
        ///  - <c>141765</c> SWMC, "MONITOR CALL TO THE SWAPPER" - MON 510B (MCHANDEL 137332 does a
        ///    GOSW on A-L12MIN with L12MIN=500 at 136764, and SWMC is the ninth arm).
        /// Then the routine and the fork inside it:
        ///  - <c>144762</c> 5ACTSWAPPER entry.
        ///  - <c>145011</c> the SWACTIVE store - the swapper WAS free and work was handed over.
        ///  - <c>145112</c> the else arm - the swapper was busy, so the request went on the
        ///    swap-wait FIFO instead.
        /// <para><b>Reading the result</b></para>
        /// Entry equal to the sum of the four callers means nothing else reaches it. Entry non-zero
        /// with 145011 zero means the swapper was never seen free. All four callers zero means the
        /// question moves upstream of 5ACTSWAPPER entirely.
        /// <para><b>The caveat that comes with this instrument</b></para>
        /// CpuND100.DiagPcWatch matches the 16-bit PC ONLY, so the same address on another level or
        /// under another page table counts as a hit - the recorded PIL is what says whether it was
        /// the routine meant. Level 12 is the ND-500 driver level. The counters are STATIC, so the
        /// reset below matters: without it a second test in the same process inherits the first
        /// test's totals.
        /// </remarks>
        /// <summary>
        /// File the call-site table is mirrored into, under the octobus temp directory, so the
        /// numbers survive a run whose host dies before the test completes.
        /// </summary>
        private const string SwapperCallSiteFile = "swapper-callsites.txt";

        /// <summary>
        /// Watches the two S3SM5 sites that stamp <c>MICFU := 3SWMESS</c>, plus a liveness control.
        /// </summary>
        /// <remarks>
        /// <para><b>Why these two addresses</b></para>
        /// `LNEWSWAP` restarts the WAITING ND-100 process only when the served message carries
        /// <c>MICFU == 3SWMESS</c> (`MP-P2-N500.NPL:135604` -&gt; `135631 GO FAR SWPD2`); every other
        /// value restarts the ND-500 side instead and the waiter sleeps on. Our served message
        /// carries `3START` (23B), which is why `place-domain` never returns and the ND-100 sits at
        /// `PENT0` idle for 94% of the command.
        /// <c>3SWMESS</c> is NEVER written by any NPL source - it appears four times, all
        /// comparisons. The only writers are in `030-S3SM5.dis`:
        ///  - <c>0o062700</c>: `SAA 5` / `STA ,X 6`  (MICFU := 5).
        ///  - <c>0o104076</c>: `SAA 5` / `STA ,X 6`, then SWFUN := 24B (MSWSWAIT), N5STA := 1
        ///    (MSGN500) - a complete message build.
        ///
        /// <para><b>No PIL filter, deliberately</b></para>
        /// `ArmSwapperHandoverWatch` pins PIL 12 because its addresses are all in the level-12
        /// driver. These are NOT - they are S3SM5, which does not run at 12. Filtering here would
        /// silently score every real hit as a miss.
        ///
        /// <para><b>The addresses are used AS PRINTED, and that is a risk</b></para>
        /// `030-S3SM5.dis`'s header states its displayed octal address IS the runtime ND-100 word
        /// address, so no listing-to-linked shift is applied. That is the opposite of
        /// `MP-P2-N500`, which needs +0o200 - and that offset is PER MODULE and must never be
        /// carried across segments. If this assumption is wrong the watch reads zero, which is why
        /// a LIVENESS CONTROL is armed alongside: `PENT0+2`, measured at ~94% of samples in the
        /// last run, so it MUST hit. Control hits + stamper zeros = the stampers really are not
        /// reached. Control zero = the watch itself is not working and the run says nothing.
        /// </remarks>
        private static void ArmSwmessStamperWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;   // no filter - S3SM5 is not PIL 12

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x65C0, "3SWMESS-stamp@0o062700");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x883E, "3SWMESS-stamp@0o104076");

            // THE TWO GUARDS THAT CAN SKIP THE 3SWMESS BUILD, and the point past them.
            //   104030  LDD ,X 100
            //   104031  JAF 4      -> 104035
            //   104036  JMP I 63   -> 104121   EARLY EXIT 1
            //   104037  LDD ,X 102
            //   104040  JAZ 3      -> 104043   (continue)
            //   104042  JMP I 57   -> 104121   EARLY EXIT 2
            //   104043  ... falls through to 104076, the MICFU := 3SWMESS store
            // Both exits leave through the same pointer with different codes. The build is reached
            // only if BOTH guards pass, and the watch says 104076 never executes - so one of these
            // fires. Watching the ENTRY (104024) too, because if that never hits either, the
            // routine is not entered at all and neither guard is the answer.
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x8814, "routine-entry@0o104024");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x881E, "EARLY-EXIT-1@0o104036");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x8822, "EARLY-EXIT-2@0o104042");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x8823, "PASSED-BOTH@0o104043");
            // CONTROL, and it must be a RARE one. The first version of this watch used PENT0+2
            // because the sampler showed it at 94% - and it fired 79,884,820 times, flooding the
            // 60-entry register log so the PIL of the interesting hits could not be read at all.
            // The per-address COUNTS survived (separate counters), but the detail did not.
            // 5ACTSWAPPER-entry hit exactly ONCE in the same run, so it proves the watch is live
            // without swamping it. (Listing 0o144762 + 0o200 = linked 0o145162 = 0xC672 - the
            // MP-P2-N500 offset, re-pinned, NOT carried over to the S3SM5 addresses above.)
            // CONTROL ADDRESS CORRECTED. The previous value 0xC672 was my arithmetic slip -
            // 0o145162 is 0xCA72, not 0xC672 - so the control watched 0o143162, hit zero, and
            // proved nothing. Liveness came instead from 0o062700's own 2 hits. Two control
            // mistakes in a row here: first one that fired 80M times and flooded the log, then one
            // at the wrong address. A control has to be RARE *and* CORRECT to be worth arming.
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        /// <summary>
        /// Arm the PC watch on the gates <c>LNEWSWAP</c> must pass to reach
        /// <c>SETS-ANSWER3</c>, so a run says which one diverts it.
        /// </summary>
        /// <remarks>
        /// <para><b>The question</b></para>
        /// <c>LNEWSWAP</c>'s OK arm sets the requesting node to <c>ANSWER(3)</c> at
        /// <c>0o135626</c> and restarts the ND-100 process at <c>0o135631</c>. Both of its gates
        /// are TRUE of our node - it is <c>SWPPING(6)</c> and its <c>MICFU</c> is <c>3SWMESS</c> -
        /// yet the node measures <c>SWPPING</c> across 100 dumps and never <c>ANSWER</c>. So
        /// control never reaches <c>0o135626</c>, and this ladder says where it goes instead.
        /// Standoff 205 has the source read; 205a has this design.
        ///
        /// <para><b>Every arm is INSIDE a branch, never on the test</b></para>
        /// Arming <c>0o135474</c> would only say <c>LNEWSWAP</c> reached its first gate, which is
        /// already known. <c>0o135476</c> is the first instruction of that gate's THEN, so a hit
        /// says the gate PASSED. That makes the set a monotone ladder - hot/cold, not values -
        /// which is the one instrument shape in this investigation that has never lied.
        ///
        /// <para><b>Eight arms, because the table holds eight</b></para>
        /// <c>DiagPcWatch</c> is one global 8-slot table, so this mode is mutually exclusive with
        /// the <c>chsws*</c> modes by design, not by accident.
        ///
        /// <para><b>Predicted before the run, so it can falsify rather than report</b></para>
        /// entry 2, OK-ARM 2, ERROR-ARM 0, SETS-ANSWER3 0, SWPD4 at least 1.
        /// <b>The informative arm is G1-PASSED.</b> If it is 2 then <c>SWPINFO</c> was set both
        /// times and the break is at gate 3 or 4. If it is 0 or 1 then the first
        /// <c>LNEWSWAP</c> ran before <c>SWMESS</c> set <c>SWPINFO</c> at <c>0o133654</c> - the
        /// swapper asked for work before the work was posted, and nothing asked again.
        ///
        /// <para><b>Addresses generated from the octal by script</b></para>
        /// Every arm-placement error in this investigation came from a hand conversion, so these
        /// were produced mechanically. A generated label cannot disagree with the value armed.
        /// </remarks>
        private static void ArmLnewswapWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;   // MP-P2-N500 is not one PIL

            // ROUND 1 OF THIS LADDER RETURNED ALL EIGHT ARMS ZERO, INCLUDING THE ENTRY - AND IT
            // COULD NOT BE READ, because every arm sat inside ONE routine. "LNEWSWAP never ran"
            // and "these addresses are wrong" produce the identical table, and nothing in it
            // separated them. The banner printed and swpfu[LNEWSWAP:2] was measured in the SAME
            // run, so the routine's function was certainly requested twice.
            //
            // Fixed by spending two of the eight slots on arms that can only fail one way:
            //  - 0xCA72 is 5ACTSWAPPER, MEASURED at 2 hits in earlier runs (standoff 190/199). It
            //    lives in the same MP-P2-N500 module, so a zero here means the watch or the
            //    module's addressing is wrong, not that SINTRAN declined anything.
            //  - 0o135443 is SWPDECODER, LNEWSWAP's REQUIRED PREDECESSOR - the GOSW that
            //    dispatches to it. Arming an address together with its predecessor is the one
            //    instrument design in this investigation that has caught its own bad reading.
            // Dropped to make room: ERROR-ARM@0o135551, already eliminated because that arm
            // ZEROES SWPINFO and SWPINFO measures non-zero; and G4@0o135607, which cannot be
            // reached unless G3 is, so G3 carries the information.
            // ROUND 2 ANSWERED ROUND 1 AND MOVED THE QUESTION UPSTREAM. Control 5ACTSWAPPER hit
            // TWICE - so the watch works and these ARE the runtime addresses - while
            // SWPDECODER-entry hit ZERO. SINTRAN never decodes a swapper function at all, so
            // nothing inside LNEWSWAP was ever going to be reached and arming its gates was
            // measuring the wrong routine.
            //
            // SWPDECODER has exactly one caller, 0o137247, behind two gates:
            //     137240   X:=N5MESSAGE
            //     137241   IF A=N5SWAP THEN          % N5SWAP=377, "MON.CALL USED BY THE SWAPPER"
            //     137244      IF X=SWMSG THEN
            //     137247         CALL SWPDECODER     % DECODE FUNCTION FROM SWAPPER
            //     137250      ELSE
            //     137256         A:=25; CALL WN5STATUS  % "YOU ARE NOT AUTHORIZE TO DO THIS"
            //
            // So this round walks THAT chain. The else arm at 0o137256 is the loud outcome: it
            // means the swapper's monitor call arrived in a message that is not SWMSG and SINTRAN
            // refused it. Registers are printed per hit, so 0o137240 also shows the actual A (the
            // MON number) and X (the message) rather than only whether the block was reached.
            // ROUND 4 EXISTS BECAUSE ROUND 3 CONTRADICTED ITSELF. Its arms at 0o137244/0o137247
            // reported 2 hits each while their straight-line PREDECESSOR 0o137240 reported 0, and
            // the arm labelled "A==N5SWAP passed" printed A=0o where that gate requires 377. Both
            // hits were foreign code at the same 16-bit PC. Note that B did NOT separate them -
            // the alias carried B=52222o, the same B as the genuine 5ACTSWAPPER hits - so the
            // register that caught the aliases in standoffs 179 and 183 would have passed this
            // one. A discriminator that worked twice is not a rule.
            //
            // THE MISSING PIECE WAS A MAPPING CONTROL. Every cold arm lives in 0o135xxx-0o137xxx
            // and the only genuine hit was at 0o145162, so "that range does not execute at these
            // PCs" and "those routines never run" were still indistinguishable. NXTMSG at
            // 0o134667 settles it: it is the ND-500 message loop, it must run once per message,
            // and the run processes well over a hundred. A large count there means the range IS
            // at its listed addresses and the cold arms are genuinely cold; a zero means every
            // arm ever placed in that range was meaningless.
            //
            // 0o137046 is where the MON number is loaded into A ("SAVE MON.CALL NUMBER IN SMCNO")
            // ahead of the whole dispatch chain, so it is upstream of every test - including the
            // N5SWAP one. If it is hot while 0o137240 is cold, an EARLIER arm of the chain is
            // catching the swapper's call and doing GO NXTMSG before it can reach N5SWAP.
            // ROUND 5. Round 4's mapping control VOIDED rounds 1-4: NXTMSG@0o134667 is the
            // CLASSIC ND-500 message loop, it runs once per message, the run processes well over
            // a hundred - and it reported ZERO. So no cold arm in 0o134xxx-0o137xxx meant what I
            // read into it, "SWPDECODER never runs" included (standoff 207, retracted).
            //
            // The cause is written in the source AT the control's own address:
            //     134667  NXTMSG:  *NNJ08=*  GO XN500   % Continue in XN500 if nd5000
            // On an ND-5000 the classic loop is patched to jump straight out to XN500 @0o134723,
            // which walks the X5FIF fifo and contains NO N5SWAP test and NO CALL SWPDECODER.
            // Everything armed since standoff 205 was the classic twin. Standoff 162's documented
            // trap, for the FOURTH time - and here the twin is the SAME routine, with the ND-5000
            // exit as the first instruction under the label.
            //
            // THIS FILE'S OWN HEADER NAMED THE RIGHT PATH ALL ALONG: "whether the XN500/SOCTO
            // octobus path brings the SAMSON CPU up". Five rounds were spent on the classic path
            // while the file being edited named the octobus one at the top. SOCTO=035546 is in
            // SYMBOL-1-LIST (L07) - a resident module, not MP-P2-N500 - so both halves are armed.
            //
            // XN500 HOT  -> the range is at its listed addresses, classic path simply bypassed.
            // XN500 COLD -> the range is not mapped at these PCs and nothing in it is readable.
            // ROUND 6 TESTS MY OWN CONTROL. Round 5 found SOCTO@0o035546 at 1025 hits - the
            // resident octobus driver is the live path - while XN500 and every MP-P2-N500 message
            // loop arm stayed cold. That was expected. What was not expected is that
            // 5ACTSWAPPER@0o145162, the arm standoffs 190 and 199 rest on, does not survive a
            // check of its own registers:
            //
            //     hit#1 L=134355o -> 0o134354 is "WHILE D><-1", a loop test
            //     hit#2 L=136240o -> 0o136237 sits beside "BUSR: CC5CPUDF=:B; GO NXTMSG"
            //
            // Neither is a CALL 5ACTSWAPPER; the known call sites are 134154, 135367, 136037 and
            // 141765. So the entry arm may be aliased foreign code exactly like 0o137244 was. Its
            // X=0o43430 (the ping node) LOOKS like corroboration but is not independent - standoff
            // 199 took that value from this same arm.
            //
            // A single aliased PC is cheap. A RUN OF CONSECUTIVE PCs aliasing, with matching
            // semantics, is not. So this round arms the routine's interior: if the entry is hot
            // while 145164/145166/145171/145175 are cold, the entry is an alias and "the wake path
            // ran" - the premise under 190 and 199 - has to be revisited.
            //
            // SOCTO and XN500 stay armed as a known-hot / known-cold pair, so this table carries
            // its own evidence that the watch is working rather than borrowing it from last run.
            // ROUND 7 - LINKED addresses at last. MP-P2-N500 is linked 0o200 words ABOVE its
            // listing addresses. That is not a discovery of mine: this file has said so since an
            // earlier session, thirty lines up in ArmSwapperMessageWatch - "Listing 0o144762 +
            // 0o200 = linked 0o145162 - the MP-P2-N500 offset, re-pinned, NOT carried over to the
            // S3SM5 addresses above". The offset is MODULE-SPECIFIC, which is why it cannot be
            // applied blindly to arms taken from other listings.
            //
            // Every arm from standoff 205 onward was derived straight from the NPL listing with
            // the offset never added, so each sat 0o200 words short of the code it named. NXTMSG,
            // XN500, SWPDECODER, LNEWSWAP, SETS-ANSWER3, the MCNO load and the N5SWAP block all
            // reported cold, and NONE of those results mean anything.
            //
            // It also dissolves the "aliasing" verdict: the two arms that DID report hits were
            // 0xBEA4 and 0xBEA7, and the relocated MCNO load is 0xBEA6 - they were inside the real
            // dispatch region, genuine code whose registers only looked wrong because the labels
            // named the wrong listing lines.
            //
            // The control at 0o145162 was right the whole time, so 190/199 stand and round 6's
            // interior test was valid.
            // ROUND 8 - THE GATE LADDER, at last on correct addresses. Round 7 was the first
            // run whose arms pointed at the routines they name, and the chain is alive end to end:
            //
            //     NXTMSG 18   XN500 149   MCNO-load 2   N5SWAP-block 2
            //     SWPDECODER 2   LNEWSWAP 2   SETS-ANSWER3 0   5ACTSWAPPER 2
            //
            // Both swapper monitor calls reach the dispatch, pass the N5SWAP test, enter
            // SWPDECODER and land in LNEWSWAP - the 2s match swpfu[LNEWSWAP:2] exactly. And
            // SETS-ANSWER3 is ZERO. So the break is INSIDE LNEWSWAP, between its entry and the
            // ANSWER(3) write, which is what standoff 205 predicted from the source and could not
            // measure because every arm was 0o200 words short.
            //
            // Each address below is written as its LISTING value with the +0o200 MP-P2-N500
            // relocation applied in code, so the offset cannot be dropped again by hand. The
            // labels print both forms.
            // ROUND 9 - ORDERING. Round 8 localised the break to one gate:
            //
            //     LNEWSWAP-entry 2   G1-PASSED 0   ERROR-ARM 0   OK-ARM 0   SETS-ANSWER3 0
            //
            // LNEWSWAP runs twice and its FIRST gate fails both times. That gate is
            //     135470  T:=5MBBANK; X:=SWMSG; *AAX HSWPI; LDDTX   % AD := SWMSG.SWPINFO
            //     135474  IF D><0 THEN                             % "Any proc. currently served?"
            // so SWMSG.SWPINFO reads ZERO at both calls, the served-process branch is skipped
            // entirely, and control falls through to SWPD4 - park the swapper, drain an empty
            // fifo. That is the run's own [MON PATH] note, "LNEWSWAP with nothing to do", and it
            // is what standoff 205 predicted from the source before any of these runs.
            //
            // But the END-OF-RUN dump reports swpInfo=0x00008E30, NOT zero. So SWPINFO is set at
            // some point and reads zero at both LNEWSWAP calls. Two candidates, different fixes:
            //   ORDERING   - SWMESS sets it at 0o133654 only AFTER both LNEWSWAP calls have been
            //                answered, so the swapper asks before the work is posted and nothing
            //                asks again.
            //   WRONG BLOCK- the SWPINFO written and the SWMSG LNEWSWAP reads are different
            //                blocks, so it is never zero and never seen at the same time.
            //
            // This round separates them by ORDER, not by counts. The per-hit register log is
            // chronological across all arms, so the SWMESS writes and the LNEWSWAP gate appear in
            // the sequence they happened. 0o135474 is armed rather than 0o135476 because at that
            // instruction D holds the SWPINFO value just loaded and X holds the address it came
            // from - the two numbers that decide between the candidates.
            // ROUND 10 - WHO ZEROES SWPINFO. Round 9 read the events in order and killed the
            // ordering hypothesis outright:
            //
            //   1 SWMESS marks requester SWPPING   X=43430o (the ping node)
            //   2 SWPINFO WRITE                    D=107060o = 0x8E30, the ping node address
            //   3 SWMESS stamps 3START             X=43230o (SWMSG)
            //   4 5ACTSWAPPER #1
            //   5 LNEWSWAP #1                      THE GATE: D=0, X=43334o
            //   6 SWPD4 park #1
            //   7 5ACTSWAPPER #2, LNEWSWAP #2      THE GATE: D=0 again
            //
            // The write happens FIRST and stores the RIGHT value - D=0o107060 is exactly the
            // 0x8E30 the end-of-run dump reports for swpInfo. So SWPINFO is written correctly and
            // before the swapper asks, and the gate still reads zero. Not ordering.
            //
            // MP-P2-N500 has TWO zeroing writers of the field. 0o135551 is LNEWSWAP's own error
            // arm and measured 0 hits. The other is 0o136057 "X:=SWMSG; *AAX HSWPI; STZTX", on
            // the EMPTY path - and Nd500CpuProcessBridge's own comment already names it:
            // "SINTRAN had taken the EMPTY path (SWMSG HSWPI:=0, SWPIN:=0 at
            // MP-P2-N500.NPL:136057-136062)". This round arms it, plus the EMPTY label above it,
            // so its position in the chronological log settles whether the value is being erased
            // between the write and the read.
            // ROUND 11 - WORD-BY-WORD THROUGH THE STORE. Round 10 killed the erase theory:
            // EMPTY / SWPINFO-ZEROED / SWPIN-ZEROED each hit ONCE and all three land AFTER both
            // LNEWSWAP calls in the chronological log. Nothing wipes the value before the gate
            // reads it, and round 9 already showed the write happens first with the right value.
            //
            // So the write and the read are looking at DIFFERENT CELLS, and the addresses hint at
            // where:
            //     SWPINFO WRITE @0o134054  X=43430o   <- the PING NODE
            //     THE GATE      @0o135674  X=43334o   <- swMsg(43230o) + 0o104
            // If the store used the ping node as its base it landed at 43534o, not 43334o, and the
            // gate would read a cell nobody wrote - which is exactly D=0.
            //
            // That is NOT yet established, because the write's X was sampled at the FIRST word of
            // "X:=SWMSG; T:=5MBBANK; *AAX HSWPI; STDTX; AAX -HSWPI", before X:=SWMSG executes, so
            // 43430o is simply the leftover from the SWPPING write on the line above. The source
            // line spans 0o133654-0o133660 and the listing gives no per-word breakdown, so rather
            // than guess which word is the STDTX this arms ALL FIVE and lets X be read as it
            // evolves. The word where X becomes 43334o - or fails to - is the answer.
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xB82C, "STORE w0 X:=SWMSG (known 1, X=43430o)@listing 0o133654 linked 0o134054");
            // THE CNVWADR SITE ITSELF. [standoff 239]
            //
            // THE WATCH TABLE HOLDS EIGHT SLOTS AND WAS FULL, so these three replace STORE w1/w2/w3
            // - which had done their job: all three reported the identical A=0o D=107060o, so the
            // value is already settled before w1 and the extra words say nothing new.
            //
            // The site word is 0xD986 = 0o154606, and the repo's own opcode table
            // (Instructions.cs, "SAD","0154600") makes that a SHIFT of A and D as one 32-bit
            // double - NOT a JPL. *CNVWADR expands INLINE; the conversion IS this arithmetic, so
            // there is no routine to step into.
            //
            // What the numbers say: 133647 loads A:=5MBBANK (0x21) and D:=X (0x4718); at the store
            // D is 0x8E30 = X<<1 and A is 0. A LINKED 32-bit AD<<1 of 0x00214718 gives 0x00428E30 -
            // exactly the ping message's ND-100 physical byte address, i.e. the correct result. A=0
            // says the high half is lost. These arms capture A and D on both sides of the shift and
            // settle whether the double shift links the two registers at all.
            //
            // Measuring rather than decoding on purpose: hand-decoding these words was wrong twice
            // (see standoff 238's correction), and the registers cannot be argued with.
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xB829, "CNVWADR SAD site@listing 0o133651 linked 0o134051");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xB82A, "CNVWADR+1@listing 0o133652 linked 0o134052");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xB82B, "CNVWADR+2@listing 0o133653 linked 0o134053");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xB830, "STORE w4@listing 0o133660 linked 0o134060");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBBB8, "LNEWSWAP-entry (known 2)@listing 0o135470 linked 0o135670");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBBBC, "THE GATE (known D=0, X=43334o)@listing 0o135474 linked 0o135674");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER (known 2)@0o145162");
        }

        /// <summary>
        /// Arm the PC watch on RUNSW's four precondition blocks, so a run says WHICH block stops
        /// START-SWAPPER short of posting its start.
        /// </summary>
        /// <remarks>
        /// <para><b>What RUNSW actually is</b></para>
        /// FUNCS 054 at <c>0o163621</c> in <c>030-S3SM5.dis</c>. It is NOT one guarded check
        /// followed by the send - it sends a SEQUENCE of swapper messages and only then posts
        /// MSWSTART. Four near-identical blocks, each shaped:
        ///  - <c>SAA n</c> then <c>JPL I</c> to R1 - a precondition check.
        ///  - <c>LDX ,B -67</c> - load the swapper message block.
        ///  - <c>STA ,X 7</c> - set SWFUN.
        ///  - <c>JPL I</c> to R2 - the SEND.
        ///  - <c>JMP I</c> to R3 - the error exit.
        ///
        /// The blocks and their SWFUN values:
        ///  - <c>0o163642</c> SAA 36.
        ///  - <c>0o163647</c> SAA 17, SWFUN := 0 (STZ ,X 7 at 0o163653).
        ///  - <c>0o163664</c> SAA 17, SWFUN := 20B.
        ///  - <c>0o163702</c> SAA 17, SWFUN := 41B.
        ///  - <c>0o163717</c> JMP to 0o163725 - reached only if all four fall through.
        ///  - <c>0o163725</c> SAA 7 = MSWSTART, then <c>0o163726</c> JPL I 170 = the send.
        ///
        /// <para><b>The pointer-word trap this decode had to survive</b></para>
        /// <c>0o163720</c>..<c>0o163724</c> disassemble as plausible instructions (MIN, ADD, FSB,
        /// IOX, STA) but are POINTER WORDS holding R1 = <c>0o63007</c>, R2 = <c>0o104236</c> and
        /// R3 = <c>0o164114</c>. Reading them as code invents a routine that is not there. The
        /// same trap sits at <c>0o104016</c>, which holds <c>0o104024</c> and renders as FSB 24.
        ///
        /// This also explains a zero from an earlier run: the task-1 watch armed
        /// <c>0o104024</c> and got hits=0. <c>0o104024</c> is a NEIGHBOUR of the real sender
        /// <c>0o104236</c>, not this path - adjacency in the listing is not dispatch.
        ///
        /// <para><b>Why this watch can be believed</b></para>
        /// The four blocks DISCRIMINATE: whichever is last to hit names the block that exited.
        /// A watch whose arms cannot disagree proves nothing, so the arms are the branch points
        /// rather than one summary address.
        ///
        /// <para><b>The sender arm is SHARED - do not read it as RUNSW's</b></para>
        /// R2 (<c>0o104236</c>) and R1 (<c>0o63007</c>) are NOT private to RUNSW. `REGRE`
        /// (FUNCS 000, @<c>0o142365</c>) reaches the identical pair through its own pointer words
        /// at <c>0o142433</c> and <c>0o142437</c>. So <c>0o104236</c> is the COMMON message sender
        /// for FUNCS routines, and a hit on it proves only that SOME FUNCS routine sent a message -
        /// never that RUNSW did. Read it as a general liveness positive; the four block arms are
        /// the only RUNSW-specific evidence in this table.
        ///
        /// And 5ACTSWAPPER is armed as the LIVENESS CONTROL -
        /// it is rare, it is at a re-pinned address, and if it reads zero the watch itself is not
        /// working and a run of zeros elsewhere says nothing at all.
        ///
        /// <para><b>No PIL filter</b></para>
        /// S3SM5 does not run at level 12; filtering would score every real hit as a miss.
        /// </remarks>
        /// <summary>
        /// Arms the PC watch on the site named by the file-system INFO message
        /// <c>* 0B:6B * ... BAK01.37603B</c> - "SINTRAN III File System / Not used".
        /// </summary>
        /// <remarks>
        /// <para><b>Why this address</b></para>
        /// <c>0o37603</c> lies inside segment <c>006-S3FS</c> - the FILE SYSTEM segment, base
        /// <c>0o26000</c> (11264 decimal), 54272 words - which matches the subsystem the message
        /// names. It disassembles as <c>135034 JPL I 34</c>, a call through the pointer word at
        /// <c>0o37637</c> holding <c>0o50124</c>. So the reported address is a CALL SITE, and
        /// <c>0o50124</c> is the routine that failed. <c>0o50124</c> is one of four entry points
        /// (<c>0o50120</c>/<c>0o50124</c>/<c>0o50127</c>/<c>0o50132</c>) that differ only in the
        /// M/K flag pair they set before joining a common body at <c>0o50134</c>.
        ///
        /// <para><b>The pointer-word trap, again</b></para>
        /// <c>0o37632</c>..<c>0o37641</c> disassemble as plausible instructions (STZ, JAP, JPC,
        /// LDT) and are POINTER WORDS. Reading them as code invents a routine that is not there -
        /// the same trap this file already records at <c>0o163720</c> and <c>0o104016</c>.
        ///
        /// <para><b>What this watch CANNOT tell you</b></para>
        /// <c>DiagPcWatch</c> matches the 16-bit PC and nothing else. Segments are mapped into the
        /// same virtual space, so a hit at <c>0x3F83</c> means "something executed at that virtual
        /// address", NOT "S3FS executed it". That is exactly taxonomy #19 - correct about the
        /// wrong object - so the arms are chosen to DISCRIMINATE rather than to confirm:
        ///  - the reported call site and its sibling call to the same target must both be
        ///    reachable, and the target entry must hit if either of them is real.
        ///  - <c>0o37630</c> and <c>0o37624</c> are the two exits of the compare at
        ///    <c>0o37577</c>, so whichever fires names the branch taken.
        ///  - 5ACTSWAPPER is the LIVENESS CONTROL: it is rare and at a re-pinned address, so if it
        ///    reads zero the watch itself is not working and every other zero here says nothing.
        ///
        /// <para><b>What is still NOT known, stated so it is not quietly assumed</b></para>
        /// The meaning of the <c>A:B</c> pair in <c>* 0B:6B *</c> is UNRESOLVED. The subsystem-name
        /// table on the pack does carry "SINTRAN III File System" as a real entry (at several
        /// ids - 1, 2, 3, 8 and 26 - in a length-prefixed record table), and "Not used" is a real
        /// message slot in <c>(SYSTEM)UE-ERMSG-EN-C05:ERR</c>, where it appears 20 times, so
        /// unassigned slots exist by design. But no reading of A and B has been confirmed against
        /// both this line and the <c>* 1170B:15B * ERS3WD</c> line, and a table-index guess that
        /// fits one of them is worth nothing. Neither literal exists anywhere in our own source,
        /// so the message is REAL SINTRAN output, not an emulator artefact.
        /// </remarks>
        /// <summary>
        /// Arms the PC watch on the MON 60 gateway and its ECSLOAD auto-retry, plus the RETURN of
        /// the file-system call that reports <c>* 0B:6B *</c>.
        /// </summary>
        /// <remarks>
        /// <para><b>The question this one is shaped to answer</b></para>
        /// `place-domain` triggers the ECSLOAD auto-retry gate: the driver returns <c>2032B</c>,
        /// the monitor prints "Loading Control Store", loads it, and RE-ISSUES the MON 60 that was
        /// refused. The control store and the swapper both load successfully - the swapper starts
        /// and answers MON 377B - and then nothing further reaches the ND-5000. So the open
        /// question is whether the RETRY ever happens.
        ///
        /// Counting gateway entries against loader entries answers it directly:
        ///  - gateway hits greater than loader hits means the command was re-issued and blocked on
        ///    the second pass.
        ///  - gateway hits equal to loader hits means the retry never happened at all.
        /// Those two have opposite implications and no single number distinguishes them, which is
        /// why both are armed rather than one summary address.
        ///
        /// <para><b>The file-system arms watch the RETURN, not the entry</b></para>
        /// Section 164 measured <c>0o37603</c> executing 155 times for ONE printed message, so
        /// entry hits cannot isolate the failure. <c>0o37604</c> is the instruction the call
        /// returns to, so the A register captured at that hit IS the return value, and
        /// <c>0o37630</c> is the arm that stores it (<c>STA ,B 2</c>) - it ran twice in the run
        /// where the message printed once.
        ///
        /// <para><b>Same caveat as every arm set here</b></para>
        /// <c>DiagPcWatch</c> matches the 16-bit PC only and segments share the virtual space, so a
        /// hit means "something executed at that address". 5ACTSWAPPER is the liveness control: if
        /// it reads zero the watch is not working and no other zero here means anything.
        ///
        /// <para><b>Addresses converted by script, not by hand</b></para>
        /// An arm in the fs6b set was typed as <c>0o37570</c> and armed as <c>0x3F70</c>, which is
        /// <c>0o37560</c> - a different address that still returned a plausible hit count. The
        /// dump prints the octal of what was ARMED rather than the label, which is the only reason
        /// it surfaced. <c>0o145162 = 0xCA72</c> below is the cross-check: it matches the
        /// independently written 5ACTSWAPPER arm in the swapper table.
        /// </remarks>
        /// <summary>
        /// Arms both return arms of <c>MON 60</c> plus its error handler and the two auto-retry
        /// constants, to settle which branch is success and which is error by measurement.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this cannot be settled by reading</b></para>
        /// Two carved sources disagree. <c>mon60-callers/INDEX.md</c> says <c>JMP 2</c> (at
        /// <c>0o146257</c>, P+1) is the success return; the ND-500 bus-interface reference says,
        /// marked byte-proven and itself a correction of an earlier inversion, that P+2 is success
        /// and P+1 is the error return with the status in A. They cannot both hold, and the
        /// difference decides whether every count taken through these arms means successes or
        /// failures. [standoff 166]
        ///
        /// <para><b>SETTLED FROM THE BYTES - the run is no longer what decides it</b></para>
        /// Applying ND-100 P-RELATIVE addressing to the gateway answers it outright:
        /// <c>0o146263 LDT 21</c> loads T from <c>0o146263 + 21 = 0o146304</c>, which holds
        /// <c>002032B</c> (ECSLOAD); the compare that follows, and the second against
        /// <c>004017B</c> at <c>0o146305</c>, gate <c>0o146271</c>, whose tail
        /// <c>0o146275 JMP -21</c> lands on <c>0o146254</c> - two words before the <c>MON</c>.
        /// That IS the retry loop, and it hangs off <c>0o146257</c> = P+1. So P+1 is the ERROR
        /// return carrying the status, P+2 is success, and <c>mon60-callers/INDEX.md</c> is wrong.
        /// [standoff 167]
        ///
        /// <para><b>Three arms of the first version of this watch were DATA WORDS</b></para>
        /// It armed <c>0o146303</c>, <c>0o146304</c> and <c>0o146305</c> as "the error handler" and
        /// "the constants". None of them is code: <c>0o146304</c>/<c>0o146305</c> are the two
        /// operands loaded by the instructions above, and <c>JPL I 23</c> jumps to the CONTENTS of
        /// <c>0o146303</c> (<c>177335</c>), not to it. All three would have reported <c>hits=0</c>
        /// in a table whose liveness control passed. The arms are now the two real outcomes -
        /// <c>0o146271</c> retry against <c>0o146277</c> no-retry - plus the retry re-entry point,
        /// which must equal the extra gateway entries if the loop is running.
        ///
        /// <para><b>The guard, since this trap has now caught four arm sets in this file</b></para>
        /// Before arming an address, check whether the disassembly line AT that address is an
        /// instruction or an operand of one nearby. The disassembler renders operand words as
        /// plausible instructions, and its <c>; -&gt; nnnnnn</c> arrow is <c>EA = P + displacement</c>,
        /// not a jump target.
        ///
        /// <para><b>A is a POINTER at the MON, a STATUS after it</b></para>
        /// <c>0o146255 AAA -173</c> sets A to the address of the parameter block immediately
        /// before the <c>MON</c>, so A captured at <c>0o146256</c> is a parameter-block pointer,
        /// NOT a status - reading one as the other produced a retracted claim in section 165. The
        /// status is in A at <c>0o146263</c>, where it has just been reloaded from the saved
        /// return by <c>0o146261</c>/<c>0o146262</c>.
        /// </remarks>
        /// <summary>
        /// The one arm set that answers BOTH open questions: whether the last <c>MON 60</c> ever
        /// returned, and how far the SINTRAN-side auto-load path got.
        /// </summary>
        /// <remarks>
        /// <para><b>Question 1 - did the last MON 60 return? One subtraction.</b></para>
        /// With the polarity settled (standoff 167/168), <c>0o146257</c> is the ERROR return and
        /// <c>0o146260</c> the SUCCESS return. Every execution of <c>0o146256</c> must come back
        /// through exactly one of them, so:
        ///  - errors + successes EQUALS gateway executions: every call returned, and the block is
        ///    after the last return, in the monitor's own code.
        ///  - errors + successes LESS THAN gateway executions: a <c>MON 60</c> was issued and never
        ///    came back - the monitor is blocked INSIDE SINTRAN's handler, which is what "process
        ///    not scheduled, machine idle" looks like from outside.
        /// The gateway arm doubles as the liveness control: a non-zero there proves the watch runs,
        /// so no separate control slot is spent.
        ///
        /// <para><b>Question 2 - where did the auto-load stop?</b></para>
        /// The three <c>&gt; Loading ...</c> console messages are in segment <c>030-S3SM5</c>, not
        /// in the ND-500 monitor program (standoff 169 - checked in both carved J04 banks and in
        /// the pack's own <c>ND-500-MON-J:PROG</c>). Mapped through the routine map's stated
        /// convention <c>runtime_word = file_word + 0x4000</c>, <c>&gt; Loading Swapper</c> sits
        /// inside <c>CHSWL</c> and <c>&gt; Allocating memory</c> inside <c>KGPIB</c>, with
        /// <c>CHSWS</c> between them - and the console never reaches the second message on any run.
        /// Whichever of these is LAST to hit names where the path stopped.
        ///
        /// <para><b>Why these arms are better than every set before them</b></para>
        /// They are entries the segment's own Ghidra symbol table declares, not addresses derived
        /// from a disassembly by hand. Four earlier arm sets in this file were aimed at operand
        /// words, at an aliased address, or at a routine the lane never executes.
        ///
        /// The <c>CHSWF</c>/<c>CHSWL</c>/<c>CHSWS</c> names read as CHeck-SWapper-something, but
        /// those expansions are NOT asserted - only the addresses and the string containment are
        /// verified, and that is all this measurement needs.
        /// </remarks>
        /// <summary>
        /// Arms the two message CALL SITES and the guard that decides whether the second one runs -
        /// answering whether the missing <c>&gt; Allocating memory</c> is a fault or a decision.
        /// </summary>
        /// <remarks>
        /// <para><b>The addresses are call sites, not symbols and not strings</b></para>
        /// These are ND/PLANC INLINE strings: the caller does <c>JPL</c> and the text follows
        /// immediately, so the print routine finds it through the link register. The reference is
        /// positional, which is why nothing in the segment resolves to a string address and why the
        /// call site is simply the word before the text. [standoff 176]
        ///  - <c>0o74337</c> prints <c>&gt; Loading Swapper</c> (inside <c>CHSWL</c>).
        ///  - <c>0o74445</c> prints <c>&gt; Allocating memory</c>.
        /// Two earlier attempts were one word off on either side of the second one: <c>KGPIB</c>
        /// <c>0o74444</c> is the last guard jump, and <c>0o74447</c> is the text itself.
        ///
        /// <para><b>What the guard decides</b></para>
        /// <c>0o74434</c>..<c>0o74444</c> compares one field against <c>52</c>, <c>53</c> and
        /// <c>76</c> (octal) and jumps to <c>0o74476</c> on any match, skipping the print. So the
        /// message's absence may be a DECISION rather than a failure to arrive, and
        /// <c>0o74476</c> is a normal continuation rather than an error bail.
        ///  - <c>0o74445</c> hit: the path reached the print, and the message should have appeared.
        ///  - <c>0o74476</c> hit with <c>0o74445</c> at zero: the print was deliberately suppressed,
        ///    which removes the missing message as evidence of the stall.
        /// Those are opposite conclusions and only both arms separate them.
        ///
        /// <para><b>These arms self-check</b></para>
        /// <c>0o74445</c> is reachable ONLY when A is none of <c>52</c>/<c>53</c>/<c>76</c>, so a
        /// genuine hit MUST show A outside that set; an aliased hit need not. That is a precondition
        /// the address itself carries, and it is how the 30 spurious <c>KGPIB</c> hits were caught -
        /// <c>0o74444</c> requires <c>A == 76</c> and its hits showed <c>A=0</c> and <c>A=1</c>.
        /// </remarks>
        private static void ArmMessagePrintWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x78D8, "CHSWL entry@0o74330");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x78DF, "PRINT LoadSwapper@0o74337");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7907, "CHSWS entry@0o74407");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x791C, "guard start@0o74434");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7925, "PRINT AllocMem@0o74445");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x793E, "guard SKIPPED to@0o74476");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCAE, "MON60 gateway@0o146256");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        /// <summary>
        /// Arms the three mutually exclusive exits of the <c>CHSWS</c> window, plus its prologue
        /// as a control.
        /// </summary>
        /// <remarks>
        /// <para><b>Why only three</b></para>
        /// Standoff 177 bounded the stall to the 21 words <c>0o74407</c>..<c>0o74434</c>: the
        /// prologue hit once, the guard at the far end hit zero. Standoff 178 decoded those words
        /// and standoff 179 read the two <c>JPL I</c> targets, which removed two candidates:
        ///  - <c>0o74411</c> calls <c>0o44030</c>, the compiler's FRAME-PUSH helper. It is not a
        ///    call this code chose, and it returns via <c>EXIT</c> at <c>0o44053</c>.
        ///  - <c>0o74425</c> calls <c>0o163637</c>, which returns by BOTH doors - its arms end at
        ///    <c>0o164114</c>, the same <c>STA ,B -77</c> error epilogue shape as <c>0o74504</c>.
        ///    So <c>0o74426</c> is that call's direct/error LANDING, not an exit of its own.
        ///
        /// <para><b>The calling convention these arms rest on</b></para>
        /// Verified from the frame helpers themselves, not derived from a neighbour:
        /// <c>0o44046</c> writes the saved link into <c>,B -74</c>, and the pop at <c>0o44067</c>
        /// reloads it and does <c>RADD CLD SA DL</c> (<c>L := A</c>) before <c>EXIT</c>. So
        /// <c>MIN ,B -74</c> increments the return address - the SKIP return - and
        /// <c>STA ,B -77</c> is the DIRECT return with a status. Same P+1/P+2 polarity as MON 60.
        ///
        /// <para><b>How to read the table</b></para>
        /// Exactly ONE of the three exits must read 1 and the other two 0:
        ///  - <c>0o74415</c> - the first bit test failed; error return with a status in A.
        ///  - <c>0o74417</c> - the second bit test said the work was already done; success return.
        ///  - <c>0o74426</c> - the call at <c>0o74425</c> came back through its error door.
        /// Any other shape is itself a finding. Two exits hot means the window ran twice, and the
        /// prologue count says so. All three cold with the prologue hot means the path leaves
        /// somewhere the decode says it cannot - which would put the decode, not the machine,
        /// under suspicion.
        ///
        /// <para><b>Already excluded, so deliberately NOT armed</b></para>
        /// <c>0o74431</c> jumps to <c>0o74476</c>, which standoff 177 measured at ZERO; and the
        /// fall-through to <c>0o74434</c> was also ZERO. Re-arming settled zeros would spend two
        /// of the eight watch slots to re-measure them.
        /// </remarks>
        /// <summary>
        /// A LADDER through the <c>CHSWS</c> window: every arm requires the one above it, so the
        /// last arm with a hit names where the path stopped.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a ladder and not exits</b></para>
        /// Standoff 179 armed the window's three exits and measured ALL THREE at zero with the
        /// prologue at one. Standoff 177 had already measured the only other two ways out
        /// (<c>0o74476</c> and the fall-through at <c>0o74434</c>) at zero. So every exit from the
        /// window is now measured at zero while the entry is measured at one: the path does not
        /// LEAVE the window, it STOPS inside it. Exits cannot narrow that further - only a ladder
        /// of required predecessors can.
        ///
        /// <para><b>The candidate 179 talked itself out of</b></para>
        /// 179 dropped the <c>0o74412</c> arm on the grounds that <c>0o74411</c> is the compiler's
        /// frame push and that arming it would only confirm the compiler emits a working prologue.
        /// That reasoning asked "does the helper have a bug" when the live question is "did the
        /// STACK OVERFLOW". The push at <c>0o44030</c> bounds-checks the stack at <c>0o44034</c>
        /// and on failure calls <c>0o44101</c> -> <c>0o43660</c>, which opens <c>IOF</c>,
        /// <c>STF I 50</c>, <c>TRA PGC</c>, <c>TRR PCR</c> - a trap handler that does NOT return.
        /// A prologue with no bug still does not come back if the stack is full.
        ///
        /// <para><b>How to read it</b></para>
        /// Reading down, the last arm with a non-zero count is the stop point:
        ///  - <c>0o74412</c> zero with <c>0o43660</c> hot: the stack overflowed in the prologue.
        ///  - <c>0o74412</c> zero with <c>0o43660</c> ALSO zero: the push neither returned nor took
        ///    its documented failure exit - the decode of <c>0o44030</c> is then wrong, not the
        ///    machine.
        ///  - <c>0o74425</c> hot and <c>0o163637</c> hot, with 179's <c>0o74426</c> and the
        ///    success landing <c>0o74427</c> both cold: the callee was entered and never came back.
        ///    That is consistent with the process PARKING on a monitor call inside it, which the
        ///    same capture reports as one stop posted with no restart - so check that before
        ///    calling it a fault.
        ///  - <c>0o163637</c> cold with <c>0o74425</c> hot: the call was issued and the callee
        ///    never started, which would mean the pointer word does not hold what the listing says.
        ///
        /// <para><b>Aliasing caveat</b></para>
        /// <c>DiagPcWatch</c> matches the 16-bit PC only, so a hit on <c>0o163637</c> must be
        /// checked against the per-hit <c>PIL</c>/<c>B</c> detail before it is believed - that is
        /// how the 30 spurious hits in standoff 177 were caught.
        /// </remarks>
        /// <summary>
        /// Looks INSIDE the callee at <c>0o163637</c>, which standoff 180 measured as entered three
        /// times and returned from zero times.
        /// </summary>
        /// <remarks>
        /// <para><b>What 180 established</b></para>
        /// The call site <c>0o74425</c> executed ONCE, the callee entry <c>0o163637</c> was reached
        /// THREE times, and neither of the caller's landing sites was reached: <c>0o74426</c> (the
        /// direct/error landing) measured zero in standoff 179, and the success landing
        /// <c>0o74427</c> is covered by 177's zeros further down. All three entries carried the
        /// same return link <c>L=0o74426</c> and the same parameters
        /// (<c>T=217o A=41o D=62000o</c>, the float accumulator that <c>STF ,B -54</c> saves), so
        /// they are the same call re-entered, not three different callers making progress.
        ///
        /// <para><b>The question these arms answer</b></para>
        /// A <c>JPL</c> is what loads <c>L</c>, so an unchanged <c>L</c> across three entries means
        /// the re-entry did NOT come through a <c>JPL</c>. There is a retry loop around this routine
        /// at <c>0o163624</c>/<c>0o163632</c>, but a call from there would leave
        /// <c>L=0o163625</c> - so that loop is NOT what we measured, and it is excluded rather than
        /// assumed.
        ///
        /// <para><b>How to read it</b></para>
        ///  - Both epilogues (<c>0o164112</c>, <c>0o164114</c>) COLD with the entry hot confirms the
        ///    routine never returns by either door, which is what the caller's cold landing sites
        ///    already imply from the other side. Two independent measurements of one claim.
        ///  - <c>0o163646</c> hot N times with the entry hot N times: every pass takes the first
        ///    arm's error exit, i.e. the same failure repeated - a retry storm, not progress.
        ///  - <c>0o163647</c> hot: the first arm succeeded at least once and the routine got
        ///    further in, so the re-entry is happening deeper than arm 1.
        ///  - Entry hot with <c>0o163645</c> AND <c>0o163646</c> both cold: it does not even finish
        ///    arm 1, so the stop is in the first two calls of the prologue.
        ///
        /// <para><b>Aliasing</b></para>
        /// Every address here is outside the ND-100's low segment and <c>DiagPcWatch</c> matches
        /// the 16-bit PC only. Standoff 180 had two aliased hits on <c>0o43660</c> that the per-hit
        /// <c>PIL</c>/<c>B</c>/<c>L</c> detail exposed (<c>PIL=0</c> against the window's
        /// <c>PIL=1</c>). Check the detail before believing any count in this table.
        /// </remarks>
        /// <summary>
        /// Splits the four-word prologue of <c>0o163637</c>, where standoff 182 measured two of the
        /// routine's three entries disappearing.
        /// </summary>
        /// <remarks>
        /// <para><b>The bound this starts from</b></para>
        /// 182 measured the entry <c>0o163637</c> at 3 and <c>0o163645</c> at 1, with both epilogues
        /// cold. The prologue is only four words, and it holds exactly two calls:
        /// <c>0o163641</c> (the frame push, <c>0o43740</c>) and <c>0o163643</c> (a call through
        /// <c>0o163721</c>). One of them swallows two entries.
        ///
        /// <para><b>An arithmetic constraint that is already available</b></para>
        /// <c>0o163644</c> is <c>RAND 0 0</c> - a NOP holding the direct-return slot - and it FALLS
        /// THROUGH to <c>0o163645</c>. So <c>0o163644</c> can never exceed <c>0o163645</c>, which
        /// measured 1. If the call at <c>0o163643</c> had returned all three times, the two landing
        /// sites would have to sum to 3 with the direct one capped at 1, forcing <c>0o163645</c> to
        /// at least 2 - which contradicts the measurement. **So the call at <c>0o163643</c> did not
        /// return three times**, and the two candidates are the two calls, nothing else.
        ///
        /// <para><b>How to read it</b></para>
        ///  - <c>0o163642</c> below the entry count: the FRAME PUSH is where entries vanish. Then
        ///    <c>0o43740</c>'s own count says whether they even reached it.
        ///  - <c>0o163642</c> equal to the entry count but <c>0o163644</c> plus <c>0o163645</c>
        ///    below it: the call at <c>0o163643</c> is where they vanish.
        ///  - Both full and the sum still short: the loss is not in the prologue at all and the
        ///    entry count is being inflated by something this table cannot see - which would put the
        ///    <c>0o163637</c> count itself, not the routine, under suspicion.
        ///
        /// <para><b>Not a bound</b></para>
        /// Three entries is what fitted in the capture window. Nothing here measures whether the
        /// re-entry is bounded, and no count from this table may be quoted as "infinite".
        /// </remarks>
        /// <summary>
        /// Walks the SECOND arm of <c>0o163637</c>, from <c>0o163647</c> - the deepest point
        /// standoff 182 measured - to the start of the third arm.
        /// </summary>
        /// <remarks>
        /// <para><b>Carries its own honesty check</b></para>
        /// <c>0o163647</c> (<c>SAA 17</c>) and <c>0o163650</c> (<c>JPL I 51</c>) are adjacent and
        /// straight line, and nothing jumps into the second. **They MUST report the same count.**
        /// If they differ, this table is lying the same way the <c>0o163637</c> entry count lied in
        /// standoff 183, and nothing else in it may be used. That is deliberate: 183's false count
        /// survived two runs and three write-ups because no other number in its table had to agree
        /// with it, and the fix is to make sure one always does.
        ///
        /// <para><b>The code being walked</b></para>
        ///  - <c>0o163650</c> calls through <c>0o163721</c>. Its direct-return landing
        ///    <c>0o163651</c> is <c>RAND 0 0</c>, a NOP that FALLS THROUGH to <c>0o163652</c> - so
        ///    both return doors converge and this call's status is discarded by the code itself.
        ///    <c>0o163651</c> therefore separates the two doors without changing the path.
        ///  - <c>0o163652</c>..<c>0o163661</c> is straight-line work against <c>,B -67</c>.
        ///  - <c>0o163662</c> calls through <c>0o163722</c>; <c>0o163663</c> is its direct/ERROR
        ///    landing and jumps out through <c>0o163723</c>; <c>0o163664</c> is its success landing
        ///    and starts the third arm.
        ///
        /// <para><b>How to read it</b></para>
        ///  - <c>0o163663</c> hot: the routine leaves arm 2 by the error door, and the stop is
        ///    downstream of that exit rather than inside this arm.
        ///  - <c>0o163664</c> hot: arm 2 completed and the stop is in arm 3 or later.
        ///  - <c>0o163662</c> hot with BOTH landings cold: the call at <c>0o163662</c> is where
        ///    control is lost - the first place in this routine where that is true, since every
        ///    call measured so far has returned.
        ///  - <c>0o163652</c> cold with <c>0o163650</c> hot: lost in the call at <c>0o163650</c>.
        /// </remarks>
        /// <summary>
        /// Bisects the whole remaining tail of <c>0o163637</c> in ONE run, from arm 3 to the last
        /// call before the epilogues.
        /// </summary>
        /// <remarks>
        /// <para><b>Why bisect instead of walking</b></para>
        /// Standoff 184 measured arm 2 completing cleanly, so the stop is at or beyond
        /// <c>0o163664</c>. Walking arm by arm costs one 15-minute run per ~15 words and the routine
        /// runs to <c>0o164113</c>. These eight arms are spread across that tail, in address order,
        /// so the LAST hot arm brackets the stop to one span and the next run can walk just that.
        ///
        /// <para><b>This reads hot/cold, NOT counts</b></para>
        /// Standoff 183's retraction came from believing the VALUE of a count. Nothing here depends
        /// on a value: the question is which arms were reached. The ladder is monotone - every arm
        /// is downstream of the one above it - so a hot arm below a cold one is a contradiction and
        /// voids the table, which is the ordering equivalent of a required-predecessor check.
        ///
        /// <para><b>The one count that IS meaningful</b></para>
        /// <c>0o164000</c> is the head of a loop closed by <c>0o164021 JMP -21</c>. Its count minus
        /// one is the number of iterations, and <c>0o164022</c> is the loop's exit. A hot
        /// <c>0o164000</c> with a cold <c>0o164022</c> is a loop that never terminates - the first
        /// genuine spin this investigation would have found, as opposed to the retry that standoff
        /// 183 withdrew. Even then the count is a WINDOW TOTAL and must not be quoted as unbounded.
        ///
        /// <para><b>Aliasing</b></para>
        /// Every count must be checked against its per-hit <c>PIL</c>/<c>B</c> detail before it is
        /// believed. Standoff 181 had an arm report 2 hits of foreign code at <c>PIL=0</c> while
        /// this path runs at <c>PIL=1</c> with <c>B=176200o</c>; read as a bare count it would have
        /// been the headline.
        /// </remarks>
        private static void ArmChswsTailBisectWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7B4, "1 arm3 start@0o163664");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7C2, "2 arm4 start@0o163702");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7E3, "3 post-arms block@0o163743");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7E8, "4 table fill@0o163750");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE800, "5 LOOP head@0o164000");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE812, "6 loop exit@0o164022");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE841, "7 call at 164101@0o164101");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE848, "8 LAST call@0o164110");
        }

        private static void ArmChswsArm2Watch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A7, "0 arm2 start@0o163647");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A8, "0b MUST EQUAL 0@0o163650");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A9, "1 callB dir land@0o163651");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7AA, "2 converge@0o163652");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7B2, "3 at callC@0o163662");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7B3, "4 callC ERR exit@0o163663");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7B4, "5 arm3 start@0o163664");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmChswsPrologueWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE79F, "0 entry@0o163637");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A1, "1 at push@0o163641");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A2, "2 push returned@0o163642");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A3, "3 at call-A@0o163643");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A4, "4 call-A ERR land@0o163644");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A5, "5 arm1 call#2@0o163645");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x47E0, "1b push entry@0o43740");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmChswsCalleeWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7915, "0 call site@0o74425");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE79F, "1 callee entry@0o163637");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A5, "2 arm1 call#2@0o163645");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A6, "3 arm1 ERROR exit@0o163646");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A7, "4 arm1 continued@0o163647");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE84A, "5 EPILOGUE ok@0o164112");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE84C, "6 EPILOGUE err@0o164114");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmChswsLadderWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7907, "1 prologue@0o74407");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x790A, "2 push returned@0o74412");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x47B0, "2b STACK OVERFLOW@0o43660");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7910, "3 past bit tests@0o74420");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7915, "4 at CALL2@0o74425");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE79F, "5 CALL2 entered@0o163637");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmChswsExitWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7907, "CHSWS prologue@0o74407");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x790D, "EXIT err-1 bittest@0o74415");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x790F, "EXIT success@0o74417");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7916, "EXIT err-2 CALL2@0o74426");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmSwapperLoadPathWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            // MON 60 accounting - gateway must equal error + success returns.
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCAE, "MON60 gateway@0o146256");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCAF, "MON60 ERROR ret@0o146257");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCB0, "MON60 OK ret@0o146260");

            // S3SM5 auto-load path, in address order; the last to hit names where it stopped.
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7871, "S3SM5 CHSWF@0o74161");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x78D8, "S3SM5 CHSWL@0o74330");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x78F9, "S3SM5 LIICO@0o74371");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7907, "S3SM5 CHSWS@0o74407");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x7924, "S3SM5 KGPIB@0o74444");
            // 0x7927 (0o74447) is the "> Allocating memory" STRING, three words into KGPIB - it was
            // armed here by mistake and reported 30 hits of string bytes executed as code at an
            // aliased address. The symbol is 0x7924. [standoff 173]
        }

        private static void ArmMon60PolarityWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCAE, "MON60 instr@0o146256");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCAF, "return P+1 JMP2@0o146257");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCB0, "return P+2 JPLI23@0o146260");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCB3, "status compare@0o146263");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCB9, "RETRY path@0o146271");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCBF, "NO-RETRY path@0o146277");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCAC, "retry re-entry@0o146254");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmMon60RetryWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCAE, "MON60 gateway@0o146256");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCCB3, "status compare@0o146263");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xFE6A, "CS loader@0o177152");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7D5, "RUNSW MSWSTART@0o163725");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F83, "S3FS call@0o37603");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F84, "S3FS RETURN A=@0o37604");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F98, "S3FS error-store@0o37630");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmFileSystem6BWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;   // S3FS is not PIL 12

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F78, "S3FS ctx@0o37570");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F7F, "S3FS compare@0o37577");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F83, "S3FS REPORTED@0o37603 JPL I 34");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F8B, "S3FS sibling@0o37613 JPL I 24");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F94, "S3FS exit-A@0o37624");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x3F98, "S3FS exit-B@0o37630");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x5054, "S3FS target@0o50124");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmRunswWatch()
        {
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;   // S3SM5 is not PIL 12

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A2, "RUNSW blk1@0o163642");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7A7, "RUNSW blk2@0o163647");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7B4, "RUNSW blk3@0o163664");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7C2, "RUNSW blk4@0o163702");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7CF, "RUNSW all-passed@0o163717");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xE7D5, "RUNSW SAA7 MSWSTART@0o163725");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x889E, "RUNSW sender R2@0o104236");
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xCA72, "CONTROL 5ACTSWAPPER@0o145162");
        }

        private static void ArmSwapperHandoverWatch()
        {
            // DELETE THE SINK FIRST. It is APPENDED, so without this a table left by a run that
            // died would sit above this run's and read as part of it - the exact staleness trap
            // this file already carries warnings about elsewhere.
            try
            {
                File.Delete(Path.Combine(Path.GetTempPath(), "retrocore-nd5000-octobus",
                                         SwapperCallSiteFile));
                File.Delete(Path.Combine(Path.GetTempPath(), "retrocore-nd5000-octobus",
                                         PageFaultInstrumentFile));
            }
            catch { /* absent is the normal case */ }

            RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();

            // LEVEL 12 ONLY. Every routine below lives in MP-P2-N500.NPL, the ND-500 driver
            // level, and the watch matches the 16-bit PC alone. Without this filter the
            // 2026-08-29 run reported 232 hits on 0o145112 that were ALL PIL=1 - a level-1 loop
            // at the same address - and they filled the entire 60-entry log, leaving exactly one
            // real sample. The counts were not merely noisy but self-contradictory: a caller
            // showed 17 hits while the routine it calls showed 0, with no way to tell which
            // number was the wrong one.
            RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = 12;

            // THE LISTING ADDRESS IS NOT THE LINKED ADDRESS. MP-P2-N500.NPL prints the
            // assembler address counter; the routine sits 0o200 (128 words) HIGHER in the linked
            // L07 image. Pinned against SYMBOLS\L07\l07-kallsyms.txt with three symbols from this
            // same module, all agreeing:
            //     SPRIO  listing 0o141633  linked 0xC41B  -> +0o200
            //     NNT12  listing 0o141706  linked 0xC446  -> +0o200
            //     SWMC   listing 0o141753  linked 0xC46B  -> +0o200
            // and the RELATIVE spacing matches exactly (NNT12->SWMC is 0o45 in both), so it is a
            // base shift and not a different build.
            //
            // MEASURED COST OF NOT KNOWING THIS, 2026-08-29: a run armed on the raw listing
            // addresses reported 17 hits on a "caller" and 232 on an "outcome" while the routine
            // itself showed 0 - all of them unrelated code that happens to live at those
            // addresses. The table was self-contradictory, which is the only reason it was caught.
            //
            // The offset is PER MODULE - do not carry 0o200 to a routine in another segment
            // without re-pinning it against kallsyms the same way.
            const int ListingToLinked = 0x80;   // 0o200 words

            void Watch(string listingOctal, string name) =>
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(
                    (ushort)(Convert.ToUInt16(listingOctal, 8) + ListingToLinked), name);

            Watch("134154", "call:MSWSWAIT-tail");
            // THE EIGHTH SLOT, AND THE ONE THAT SEPARATES TWO THINGS THE OTHERS CANNOT.
            // TRAPDECODER's trap-46 arm can be REACHED and then BAIL before it ever calls
            // 5ACTSWAPPER (MP-P2-N500.NPL:135342-135351):
            //     IF 5INITFLAG BIT BRESPLACE OR SYSINITFLAG NBIT BSWSTARTED THEN
            //        X:=L; CALL 5RRTWT; GO NXTMSG      % restart the proc, handle the next message
            // "reached and bailed" and "never reached" are the SAME cell without this address, and
            // this bring-up deliberately never runs START-SWAPPER - so BSWSTARTED may well be clear
            // and every page fault may be taking this exit. That is the primary suspect in PLAN.md
            // A3, and it costs one watch slot to rule in or out.
            Watch("135351", "bail:NOT-BSWSTARTED");
            Watch("135367", "call:TRAPDECODER-pagefault");
            Watch("136037", "call:SWPD4-fifo-drain");
            Watch("141765", "call:SWMC-mon510");
            Watch("144762", "5ACTSWAPPER-entry");
            Watch("145011", "HANDOVER-taken-SWACTIVE");
            Watch("145112", "queued-on-swapwait-fifo");
        }

        /// <summary>
        /// Print the <c>5ACTSWAPPER</c> call-site counters armed by
        /// <see cref="ArmSwapperHandoverWatch"/>, with the first few hits and their registers.
        /// </summary>
        /// <param name="label">
        /// Where in the run this report was taken, so two reports can be told apart.
        /// </param>
        private static void DumpSwapperHandoverWatch(string label)
        {
            // WRITE TO A FILE AS WELL AS TO TestContext.Out, AND FLUSH IMMEDIATELY.
            //
            // MEASURED 2026-08-29: this table WAS computed and printed at 12:59 on a run whose
            // host then died before the test completed - and `dotnet test` discards TestContext.Out
            // for a test that never finishes, so the answer was produced and lost. Two runs in a
            // row died that way.
            //
            // An instrument whose output only survives a CLEAN EXIT is useless on exactly the runs
            // that need it most: the long ones, which are the ones that die. The file is appended
            // and flushed per report, so a killed host still leaves the table on disk.
            var sink = new StringBuilder();
            void Emit(string line)
            {
                TestContext.Out.WriteLine(line);
                sink.AppendLine(line);
            }

            // THE PC WATCH BEING UNARMED MUST NOT SKIP THE OTHER INSTRUMENTS. This block used to
            // `return` here, which threw away the path-trace section below - run399 armed the trace,
            // the guest produced it, and this method dropped it on the floor because a DIFFERENT
            // instrument was not armed. One more entry in the same taxonomy, this time in the
            // reporting layer rather than the arming layer: a report that exits early is as good as
            // a probe that was never armed.
            Emit($"----- PC watch table ({label}) -----");
            bool pcWatchArmed = RetroCore.CPU.ND100.CpuND100.DiagPcWatchCount != 0;
            if (!pcWatchArmed) Emit("  (not armed)");
            for (int i = 0; pcWatchArmed && i < RetroCore.CPU.ND100.CpuND100.DiagPcWatchCount; i++)
            {
                Emit(
                    $"  {RetroCore.CPU.ND100.CpuND100.DiagPcWatchName[i],-28} @0o{Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagPcWatchList[i], 8)}"
                    + $"  hits={RetroCore.CPU.ND100.CpuND100.DiagPcWatchHits[i]}");
            }
            // THE TABLE MUST STATE WHETHER IT IS SELF-CONSISTENT. Two invariants hold by
            // construction, because these addresses are not independent:
            //   callers == entry     a caller cannot outnumber the routine it calls
            //   entry   == outcomes  5ACTSWAPPER leaves by exactly one of its two arms
            // On 2026-08-29 the first was violated 17-vs-0 and the table was only caught by eye.
            // Every other instrument in this tree prints its own reconciliation - the page-fault
            // census, the growable counter, the peer's watch dropped= line - and each exists
            // because someone once read a plausible number that was wrong. Printing it here means
            // a future table says "I am inconsistent" instead of needing somebody to notice.
            //
            // LOOK THE ROLES UP BY NAME, NEVER BY INDEX. This block first used Hits[0..3] as "the
            // callers" and Hits[4] as "the entry". Adding one watch in the middle - which happened
            // the same day, for the BSWSTARTED bail - silently re-points every term and yields a
            // confident, wrong [consistent]. An invariant that a line inserted above it can break
            // is not an invariant.
            long HitsOf(string name)
            {
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagPcWatchCount; i++)
                    if (RetroCore.CPU.ND100.CpuND100.DiagPcWatchName[i] == name)
                        return RetroCore.CPU.ND100.CpuND100.DiagPcWatchHits[i];
                return -1;   // negative poisons the sum, so a rename surfaces as INCONSISTENT
            }

            long callers  = HitsOf("call:MSWSWAIT-tail") + HitsOf("call:TRAPDECODER-pagefault")
                          + HitsOf("call:SWPD4-fifo-drain") + HitsOf("call:SWMC-mon510");
            long entry    = HitsOf("5ACTSWAPPER-entry");
            long outcomes = HitsOf("HANDOVER-taken-SWACTIVE") + HitsOf("queued-on-swapwait-fifo");

            // The bail is NOT a term in the invariant: it is a caller REACHED and turned back
            // before the call, so it explains a low caller count rather than breaking the sum.
            long bailed   = HitsOf("bail:NOT-BSWSTARTED");

            // ONLY THE SWAPPER TABLE HAS THIS INVARIANT. The watch table is now shared by several
            // arm sets (swapper handover, RUNSW, 3SWMESS, fs6b), and the terms above are looked up
            // BY NAME with a -1 miss - so for any other arm set every term is negative and the sum
            // would print *** INCONSISTENT ***. That is a FALSE ALARM about a perfectly good run,
            // and a reader has no way to tell it from a real one. An instrument that cries wolf on
            // a table it does not describe is worse than one that stays quiet, so it states that it
            // does not apply instead.
            if (!pcWatchArmed)
            {
                // Nothing to reconcile - already said "(not armed)" above. Saying it twice would
                // read as a second, separate finding.
            }
            else if (entry < 0)
            {
                Emit("  (no INVARIANT for this arm set - the swapper-handover terms are not armed)");
            }
            else
            {
                // Emit(), not TestContext.Out - the invariant is the FIRST thing a reader needs and
                // it went missing from the on-disk sink on the run that finally produced a table.
                Emit(
                    $"  INVARIANT callers={callers} entry={entry} outcomes={outcomes} (bailed={bailed})"
                    + (callers == entry && entry == outcomes
                        ? "  [consistent]"
                        : "  *** INCONSISTENT - DO NOT QUOTE ANY CELL OF THIS TABLE ***"));
            }

            if (pcWatchArmed)
            {
                Emit($"  ----- first {RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog.Count} hits with registers -----");
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog.Count; i++)
                    Emit("    " + RetroCore.CPU.ND100.CpuND100.DiagPcWatchLog[i]);
            }

            // BOUNDED (PC, PIL) PATH TRACE (armed by RETROCORE_ND5000_PATHTRACE, see
            // ArmPathTraceFromEnv). Printed here so BOTH beds get it: the arm-block PC watches
            // live only in the short bring-up, and two runs were already lost to arming a probe
            // in the test that was not being run. Says "(not armed)" rather than printing nothing,
            // because a silent absence and an armed-but-never-triggered instrument must not look
            // alike.
            if (!RetroCore.CPU.ND100.CpuND100.DiagPathTraceArmed)
            {
                Emit("  ----- PATH TRACE: (not armed) -----");
            }
            else
            {
                Emit($"  ----- PATH TRACE @0o{Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagPathTracePc, 8)}"
                     + $" PIL={RetroCore.CPU.ND100.CpuND100.DiagPathTracePil}"
                     + $" triggers={RetroCore.CPU.ND100.CpuND100.DiagPathTraceTriggerHits}"
                     + $" rows={RetroCore.CPU.ND100.CpuND100.DiagPathTraceLog.Count} -----");
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagPathTraceLog.Count; i++)
                    Emit("    " + RetroCore.CPU.ND100.CpuND100.DiagPathTraceLog[i]);
            }

            // ND-100 OWN MONITOR-CALL CENSUS. Always printed - it needs no arming, and its whole
            // value is answering "did the ND-100 ever attempt this call at all", which cannot be
            // seen from the ND-500 MON log.
            {
                var mc = RetroCore.CPU.ND100.CpuND100.DiagNd100MonCounts;
                var sbMon = new System.Text.StringBuilder("  ----- ND-100 OWN MON calls: ");
                int distinct = 0;
                for (int i = 0; i < mc.Length; i++)
                {
                    if (mc[i] == 0) continue;
                    distinct++;
                    sbMon.Append($"{Convert.ToString(i, 8)}B={mc[i]} ");
                }
                if (distinct == 0) sbMon.Append("(none executed) ");
                sbMon.Append("-----");
                Emit(sbMon.ToString());
            }

            if (RetroCore.CPU.ND100.CpuND100.DiagNd100MonDetailNumber >= 0)
            {
                Emit($"  ----- ND-100 MON DETAIL (MON {Convert.ToString(RetroCore.CPU.ND100.CpuND100.DiagNd100MonDetailNumber, 8)}B)"
                     + $" rows={RetroCore.CPU.ND100.CpuND100.DiagNd100MonDetailLog.Count} -----");
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagNd100MonDetailLog.Count; i++)
                    Emit("    " + RetroCore.CPU.ND100.CpuND100.DiagNd100MonDetailLog[i]);
            }

            // LOGICAL READ WATCH (armed by RETROCORE_ND5000_LOGREAD). Own guard, own "(not armed)".
            if (RetroCore.CPU.ND100.CpuND100.DiagLogReadAddr == 0xFFFFFFFF)
            {
                Emit("  ----- LOG READ: (not armed) -----");
            }
            else
            {
                Emit($"  ----- LOG READ @0o{Convert.ToString((int)RetroCore.CPU.ND100.CpuND100.DiagLogReadAddr, 8)}"
                     + $" pil={RetroCore.CPU.ND100.CpuND100.DiagLogReadPil}"
                     + $" hits={RetroCore.CPU.ND100.CpuND100.DiagLogReadHits}"
                     + $" rows={RetroCore.CPU.ND100.CpuND100.DiagLogReadLog.Count} -----");
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagLogReadLog.Count; i++)
                    Emit("    " + RetroCore.CPU.ND100.CpuND100.DiagLogReadLog[i]);
            }

            // LOGICAL WRITE WATCH (armed by RETROCORE_ND5000_LOGWATCH). Own guard, own "(not
            // armed)" line - see the run399 loss where one unarmed instrument silenced an armed one.
            if (RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr == 0xFFFFFFFF)
            {
                Emit("  ----- LOG WATCH: (not armed) -----");
            }
            else
            {
                Emit($"  ----- LOG WATCH @0o{Convert.ToString((int)RetroCore.CPU.ND100.CpuND100.DiagLogWatchAddr, 8)}"
                     + $" pil={RetroCore.CPU.ND100.CpuND100.DiagLogWatchPil}"
                     + $" hits={RetroCore.CPU.ND100.CpuND100.DiagLogWatchHits}"
                     + $" rows={RetroCore.CPU.ND100.CpuND100.DiagLogWatchLog.Count} -----");
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagLogWatchLog.Count; i++)
                    Emit("    " + RetroCore.CPU.ND100.CpuND100.DiagLogWatchLog[i]);
            }

            // PHYSICAL WRITE WATCH (armed by RETROCORE_ND5000_MEMWATCH). Guarded on its OWN state,
            // never on another instrument's - see the path-trace note above and the run399 loss,
            // where an unarmed PC-watch table returned early and silenced an armed path trace.
            if (RetroCore.CPU.ND100.CpuND100.DiagMemWatchAddr == 0xFFFFFFFF)
            {
                Emit("  ----- MEM WATCH: (not armed) -----");
            }
            else
            {
                Emit($"  ----- MEM WATCH @0o{Convert.ToString((int)RetroCore.CPU.ND100.CpuND100.DiagMemWatchAddr, 8)}"
                     + $" (phys word 0x{RetroCore.CPU.ND100.CpuND100.DiagMemWatchAddr:X6})"
                     + $" hits={RetroCore.CPU.ND100.CpuND100.DiagMemWatchHits}"
                     + $" rows={RetroCore.CPU.ND100.CpuND100.DiagMemWatchLog.Count} -----");
                for (int i = 0; i < RetroCore.CPU.ND100.CpuND100.DiagMemWatchLog.Count; i++)
                    Emit("    " + RetroCore.CPU.ND100.CpuND100.DiagMemWatchLog[i]);
            }

            // The whole point of the sink: land it on disk before anything else can go wrong.
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "retrocore-nd5000-octobus");
                Directory.CreateDirectory(dir);
                string sinkPath = Path.Combine(dir, SwapperCallSiteFile);
                File.AppendAllText(sinkPath, sink.ToString());
                TestContext.Out.WriteLine($"  (table also written to {sinkPath})");
            }
            catch (Exception ex)
            {
                // Never let a diagnostic sink fail the run it is diagnosing.
                TestContext.Out.WriteLine($"  (could not write the call-site table to disk: {ex.Message})");
            }
        }

        /// <summary>
        /// Print the page-fault and translation instruments this lane has been blind to, and
        /// mirror them to disk beside the call-site table.
        /// </summary>
        /// <param name="label">
        /// Where in the run the report was taken, so two reports can be told apart.
        /// </param>
        /// <remarks>
        /// <para><b>Why these six, and why they were not here already</b></para>
        /// An audit by the classic-lane session on 2026-08-29 compared which diagnostics each lane
        /// actually CALLS. Six exist and neither lane called them; six more were called by the
        /// classic lane only - and that column is precisely the list of things this lane is blind
        /// to. Every one of them is correct, committed code that was silent because nothing invoked
        /// it. That is five such instruments found in one session, so it is a pattern and not bad
        /// luck: an instrument with no caller is indistinguishable from an instrument that does not
        /// exist.
        /// <para><b>They answer THE open question directly</b></para>
        /// The blocker is that no page fault is ever raised on this lane while the classic lane
        /// raises them constantly. A fault never RAISED and a fault raised-then-SWALLOWED look
        /// identical from outside, so the pair that separates them is the census/ring against
        /// UncaughtProtectionFaults - and the translation report says whether the MMU was even
        /// asked.
        /// <para><b>Which of them work on which round</b></para>
        ///  - servicer-side (census, ring) run on BOTH rounds - the servicer is shared.
        ///  - CPU-side (trap conditions, translations, demand trail, uncaught faults) exist on
        ///    <c>CpuND500</c> only, so on the hardware round they print a line saying so rather
        ///    than nothing. A blank where a number should be reads as zero, and zero is a claim.
        /// </remarks>
        private void DumpPageFaultInstruments(string label)
        {
            var sink = new StringBuilder();
            void Emit(string line)
            {
                TestContext.Out.WriteLine(line);
                sink.AppendLine(line);
            }

            // PGF IS A *FATAL*-CLASS TRAP - CpuND500.Trap.cs:22 and :109, from ND-05.009.4 ch.6:
            //   Ignorable      may be DISABLED, no effect on execution (IVO, DZ, FU, FO, BO, ...)
            //   Non-ignorable  must be handled, propagated to the mother domain (XSE, IIC, IOS, ISE, PV)
            //   Fatal          make execution impossible, reported to the I/O processor
            //                  (THM, PGF, PWF, PRF, HF)
            // PGF = bit 38, FATAL. So "no page fault was raised" on this lane CANNOT be explained
            // by the trap being disabled - a Fatal trap is neither disableable nor ignorable. That
            // rules out the whole "it is off and that is correct" branch WITHOUT a run, and it is
            // why the translation count is the FIRST number to read.
            Emit($"----- page-fault instruments ({label}) -----");
            Emit("  PGF is FATAL class (bit 38) - not disableable, so absence is not \"ignored\"");
            // HOW TO READ where= IN THE RECORDS BELOW. Values from the NDIX kernel header
            // machine/icb.h:72-78, mirrored at CpuND500.MMU.cs:160 - verified there, not taken
            // second-hand:
            //     0xD PFZPST  zero in the PST entry          <- the segment is not described at all
            //     0xE PFZ1    zero in the 1st-level table    <- a DEEP failure
            //     0xF PFZ2    zero in the 2nd-level table    <- textbook demand paging, ORDINARY
            //     0x2 PVWVIOL write protect violation
            //     0x40 MMINST fault on the I-channel (instruction side, not data)
            // A zero L1 and a zero L2 are two different problems that present as one symptom, and
            // only this field separates them - so read where= BEFORE concluding anything about a
            // fault count. Measured on the classic lane the same day: one address faulted PFZ2
            // (ordinary, serviced, never faulted again) while another faulted PFZ1 in the same
            // region, which is a much deeper defect.
            Emit("  where=: 0xD PFZPST(no PST entry)  0xE PFZ1(deep)  0xF PFZ2(ordinary demand page)"
               + "  |0x2 write-violation  |0x40 I-channel");

            // TRANSLATION FIRST - it is UPSTREAM of the other two. "Was the MMU even asked?"
            // comes before "was a fault raised" and before "was a raised fault lost": if the walk
            // never ran, no fault could arise and the rest answer a question that does not arise.
            if (_att?.Cpu is CpuND500 pre)
                Emit("  translate:  " + pre.SegmentTranslationReport());

            // Shared servicer - valid on both rounds.
            var srv = St?.Servicer;
            Emit(srv == null
                ? "  (no servicer)"
                : "  census: " + srv.PageFaultCensusReport());
            if (srv != null)
                Emit("  ring:   " + srv.PageFaultRingReport());

            // THE DENOMINATOR FOR "no decline storm". The storm detector needs CONSECUTIVE declines
            // of the same MICFU and any serviced message resets the streak - and this lane services
            // a watchdog constantly, so an INTERLEAVED refusal loop can never trip it. A large total
            // here beside a silent detector is exactly that loop. Reported to another session as a
            // clean elimination on 2026-08-29 when it was only ever an elimination of the tight case.
            Emit("  declines: " + (srv == null ? "(no servicer)" : srv.DeclineTotals()));

            // CpuND500-only. On the hardware round _att is null by construction.
            if (_att?.Cpu is CpuND500 mac)
            {
                // IDENTITY BESIDE BOTH TRAP COUNTERS.
                //
                // Standoff 263: the CPU's per-condition census says NO protect violation all run,
                // while the servicer reports trapsPosted=1 lastTRAPN=44B - and 44B octal is 36
                // decimal, exactly TrapCondition.PV's bit index. PV is in range of the 64-slot
                // census, so a raised PV would have been counted. Either the post bypassed
                // RaiseTrap, or the two counters describe DIFFERENT CpuND500 objects.
                //
                // _trapCountByCondition is a per-instance array. Printing the instance identity
                // is what settled the identical disagreement between a RAM watch and a port probe
                // in standoff 226a - an object hash costs nothing and removes a whole class of
                // wrong conclusion.
                Emit($"  cpu#{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(mac)} "
                     + "traps:      " + mac.TrapConditionReport());
                Emit("  demand:     " + mac.DumpDemandTrail());
                // THE COUNT ALONE IS THE LEAST USEFUL PART, AND FOR WEEKS IT WAS ALL WE PRINTED.
                //
                // This read 6, 9, 20, 135 and 253 across the DOM queue and was never quoted in any
                // status report, because a bare counter with no explanation invites being skipped.
                // The full report has existed the whole time and was never called. It splits the
                // number into the two DIFFERENT failures behind it, in its own words:
                //   a faulted READ  returns zero, and the instruction consumes it as a value;
                //   a faulted WRITE stores nothing, and the program believes the store happened.
                // On the CPU-STAT lane 134 of 135 were WRITES - silently discarded stores.
                Emit($"  uncaughtProtectionFaults={mac.UncaughtProtectionFaults}");
                Emit("  " + mac.UncaughtProtectionFaultReport());
            }
            else
            {
                Emit("  (CPU-side trap/translate/demand instruments are CpuND500-only - "
                   + "not available on the hardware round)");
            }

            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "retrocore-nd5000-octobus");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, PageFaultInstrumentFile), sink.ToString());
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"  (could not write the page-fault report to disk: {ex.Message})");
            }
        }

        /// <summary>
        /// File the page-fault instrument report is mirrored into, for the same reason the
        /// call-site table is: a run whose host dies loses TestContext.Out entirely.
        /// </summary>
        private const string PageFaultInstrumentFile = "swapper-pagefaults.txt";

        private string Nd5000StateLine(string label)
        {
            // Sticky capture - see CaptureSwapperListOnce.
            CaptureSwapperListOnce();
            // ROUND-AGNOSTIC PC/stopMode. The macro round has a CpuND500 with CpuRegisters; the
            // hardware round has a CpuND5000UC whose program counter is its own P register. Printing
            // the same two fields for both is what makes the rounds comparable at all - a state
            // line that only works on one round cannot be diffed against the other.
            string pcText, stopText;
            if (_att != null)
            {
                var rr = _att.Cpu.CpuRegisters;
                pcText = $"0x{(uint)rr.PC:X8}";
                stopText = _att.Cpu.StopMode.ToString();
            }
            else if (_hwAtt != null)
            {
                pcText = $"0x{_hwAtt.Cpu.Regs.P:X8}";
                // NAME THE MICROWORD PARK, do not just number it. [task #5, 2026-09-07]
                //
                // run485 measured the microword round parking at mpc=0o103 after its ONE monitor
                // call, with the MON path completely clean (forwarded=1, 3MONCO=1, restart
                // posted=1 seen=1 taken=1, answers 12/12 inserted, answeredByCsharpEmulation=0).
                // So nothing is wrong with the messaging - the question is where the microcode
                // goes AFTER resuming, and a bare octal micro-PC does not say.
                //
                // These four are labels in MICRO-5800-B30.LABE and they are the ones that matter:
                //   0o100 TRAP   0o101 NOTHING   0o102 FATAL   0o103 DUMMY
                // DUMMY is the documented dead end for an ILLEGAL INSTRUCTION - the ND-5000
                // microcode skill records "PIA clear -> ILLEG->DUMMY hang" for privileged
                // instructions, PIA being macrostatus bit 1, sourced from pcb_pia at PCB offset
                // 0xC8. The standalone tests seed it explicitly (SeedDomainInfoTablePia,
                // "else privileged dctsb traps"); on the live lane SINTRAN must supply it, and
                // nothing has ever checked that it does.
                string mpcName = _hwAtt.Cpu.State.Mpc switch
                {
                    0x40 => " TRAP",
                    0x41 => " NOTHING",
                    0x42 => " FATAL",
                    0x43 => " DUMMY(illegal-instruction dead end)",
                    _ => string.Empty,
                };
                stopText = $"mpc=0o{System.Convert.ToString(_hwAtt.Cpu.State.Mpc, 8)}{mpcName}";
                // THE STATION'S CAUGHT MICROWORD FAULT, ON THE STATE LINE (2026-09-08). The tick
                // loop catches an exception thrown by a microword, stops the CPU and logs
                // "MICROWORD FAULT @Mpc=..." through Logger.Log(Device) - which never reaches this
                // transcript. run655 sat at P=0x08000CDA Mpc=0o246 for two 900 s windows with
                // "RaiseTrap entries (0)" and nothing else, and the cause (an InvalidOperationException
                // "Post-indexed TYP,BI ... honest halt" from the OCA decoder) was only found by
                // re-executing the instruction in a unit test. Print it where the eye lands.
                var uwFault = St?.LastMicrocodeError;
                if (uwFault != null)
                {
                    stopText += $" MICROWORD-FAULT@0o{System.Convert.ToString(St!.LastMicrocodeErrorMpc, 8)}"
                              + $" {uwFault.GetType().Name}: {uwFault.Message}"
                              // The first frames name the array (B31: the message alone could not).
                              + $" | stack: {(uwFault.StackTrace ?? "").Replace("\r", "").Replace("\n", " <- ").Substring(0, System.Math.Min(1500, (uwFault.StackTrace ?? "").Length))}";
                }
                // THE CURRENT PROCESS SEGMENT'S DIT BYTES (2026-09-08, run670): TRAPSET composed
                // TE = 0 for the process `run` started, so its page fault became "TRAP HANDLER
                // MISSING". The macro bridge prints the same bytes for its round.
                stopText += " | " + _hwAtt.Cpu.DescribeProcessSegmentDit();
            }
            else
            {
                pcText = "(no cpu)";
                stopText = "(no cpu)";
            }
            // ACCP COUNTERS ON EVERY STATE LINE.
            //
            // These already existed, but ONLY inside the ACCP dump section, which is printed at
            // stop-system. A run that dies before then carries no ACCP numbers at all - and the
            // microword round dies at the very first `status` with "Error when loading Control
            // Store". Counting `cmd=` lines in that log yields zero and looks like "no commands
            // were ever sent", when it only means "the section never printed". That absent-report
            // reading nearly bought a wrong fix in the octobus frame routing (taxonomy #27).
            //
            // The state line is emitted at every step, so putting the counters here guarantees the
            // numbers exist BEFORE any fatal. `mprun` is the gate that decides whether the real
            // microcode executes at all (ServiceMicrocodeOnClock returns early unless it is set by
            // STAMIC0), which is exactly what has to be known when the CS load fails.
            string accpText = "(no station)";
            var stAccp = _live?.Station;
            if (stAccp != null)
            {
                accpText = $"accpCmds={stAccp.AccpCommandLog.Count}"
                    + $" accpUnans={stAccp.AccpUnansweredCount}"
                    + $" accpIdle={stAccp.AccpIdle}"
                    + $" mprun={stAccp.MicroprogramRunning}"
                    + $" uwPerClk={stAccp.MicrowordInstructionsPerClock}"
                    + $" svcMbox={stAccp.ServiceMailboxOnClock}";
            }

            ushort inStatus = (ushort)_octobus.Read(2);
            // PSTP is worth carrying here: a run whose MMU walks SINTRAN's real physical segment
            // table and one that fell back to the emulator-built table look identical from
            // outside until something faults. 0 = the control-store cell PSTBASE (0o21) was still
            // unpatched when the microprogram started.
            return $"[{label}] ND-5000 round={(HardwareRound ? "HW-microcode+ACCP" : "macro")} "
                 + $"st={_live.StationNumber} PC={pcText} stopMode={stopText} "
                 + $"octobus.IN=0x{inStatus:X4} (rxData={((inStatus & 0x08) != 0 ? 1 : 0)}) "
                 + $"{accpText} "
                 + $"PSTP=0x{St!.LoadedPstp:X8} CTXBASE=0x{St!.LoadedContextBlockBase:X8} "
                 // Where the LAST 23B/25B start actually resolved its context block, and whether the
                 // CPU took it. startTaken=False means the servicer answered the placeholder way and
                 // SWPFU stayed SWACTIVE(0) = ESWPFATAL = the console's "Fatal error from Swapper".
                 // startSeen=0 means SINTRAN's 3START never reached the mailbox walk AT ALL - a
                 // completely different bug from "it arrived and we declined it".
                 + $"startSeen={St!.Servicer?.StartMessagesSeen ?? 0} "
                 + $"startMicfu={System.Convert.ToString(St!.Servicer?.LastStartMicfu ?? 0, 8)}B "
                 // SWPINFO=0 means SINTRAN started the swapper with NO work attached (SWMESS:435).
                 + $"swpInfo=0x{(St!.Servicer?.LastStartSwpInfo ?? 0):X8} "
                 + $"swMsg=0x{(St!.Servicer?.LastStartMsgBase ?? 0):X8} "
                 + $"startCtx=0x{(St!.Servicer?.LastStartContextAddress ?? 0):X8} "
                 + $"startX5CPU={St!.Servicer?.LastStartX5Cpu ?? 0} "
                 + $"startTaken={St!.Servicer?.LastStartTaken} "
                 // MCNO 377B IS the swapper's own MON call - verified in the swapper's bytes, not
                 // by name: SWAPPER-K01.PSEG issues MON 377B from 16 sites (CALLG to the segment-31
                 // trampoline, MON number in the low halfword). [standoff 200]
                 //
                 // AND "N5SWAP" IS A REAL SYMBOL - standoff 200 said it was unsourced and that was
                 // wrong. MP-P2-N500.NPL:1273 has "SYMBOL N5SWAP= 377  % MON.CALL USED BY THE
                 // SWAPPER", and MP-P2-PERF-SAMP.NPL:1100 repeats it. I had grepped
                 // N500-SYMBOLS.SYMB, found nothing, and called the name invented - concluding
                 // from a null result about the file I happened to search. [standoff 207]
                 //
                 // The parked PC identifies the caller exactly: 0x08008255 = 0o1000101125 =
                 // 0o1000101077 + 22 bytes, the return address of the MON 377B CALLG at
                 // 0o1000101077, whose next instruction is `if -k go $10` - the K-flag test on the
                 // answer. So a run ending at that PC is parked in the swapper, mid-monitor-call.
                 //
                 // SINTRAN dispatches THAT through SWPDECODER on the message's SWPFU; swpfu=0 is
                 // SWACTIVE = the ESWPFATAL slot.
                 + $"ansMON={System.Convert.ToString(St!.Servicer?.LastAnswerMonNumber ?? 0, 8)}B "
                 + $"ansSWPFU={System.Convert.ToString(St!.Servicer?.LastAnswerSwpfu ?? 0, 8)}B "
                 // SWPSTAT decides SINTRAN's branch on the SWPFU=1 (LNEWSWAP) path: non-zero is
                 // "error answer from swapper" and the code is propagated to the process. Nothing
                 // in this emulator writes it, so a non-zero here is an error we never intended.
                 + $"ansSWPSTAT={System.Convert.ToString(St!.Servicer?.LastAnswerSwpStat ?? 0, 8)}B "
                 // Did WE tell SINTRAN the ND-500 trapped? trapsPosted=0 while the console prints
                 // a trap report means the report is not ours and the message came from elsewhere.
                 //
                 // ALWAYS READ THE PAIR, NEVER trapsPosted ALONE. Posted counts only SUCCESSFUL
                 // posts; a trap we tried to report and could not resolve a message for is
                 // declined silently. So attempted>posted means the traps HAPPENED and were
                 // dropped here, while attempted=posted=0 means the CPU never trapped at all -
                 // opposite investigations, and a lone zero cannot tell them apart. This is why
                 // MonitorCallRestartsSeen has a Taken beside it too.
                 // The servicer's view of the SAME question, with the identity of the CPU it
                 // is attached to - see the cpu# note on the census above. If these two hashes
                 // differ, the counters were never describing the same machine. [standoff 263]
                 + $"servicerCpu#{(LiveCpuIdentity != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(LiveCpuIdentity) : 0)} "
                 + $"trapsAttempted={St!.Servicer?.TrapStopsAttempted ?? 0} "
                 + $"trapsPosted={St!.Servicer?.TrapStopsPosted ?? 0} "
                 + $"lastTRAPN={System.Convert.ToString(St!.Servicer?.LastTrapNumber ?? 0, 8)}B "
                 + $"lastTrapP=0x{(St!.Servicer?.LastTrapPc ?? 0):X8} "
                 + $"lastTrapAddr=0x{(St!.Servicer?.LastTrapAddress ?? 0):X8} "
                 // P1 = the TRAPPING P, the instruction that actually failed. lastTrapP above is
                 // the RESTART P - what SINTRAN is told and what it prints as "At program address",
                 // and it runs AHEAD of the fault (measured 6 bytes / 3 instructions in the 5SWAP
                 // case). Disassemble P1, never lastTrapP. ND-05.017.01 ch.6 STEP 2 has the engineer
                 // read both for exactly this reason; printing only one is what cost days there.
                 // P1 EXISTS ONLY ON CpuND500, so on a hardware round it must say so rather than
                 // print 0 - a zero here would read as "the trapping P was address 0", which is a
                 // claim, and a false one. This exact deref (from a blanket _att -> _att! rewrite)
                 // is what threw the NullReferenceException that lost the first hw-cpu table.
                 + (_att != null ? $"cpuP1=0x{_att.Cpu.regs.P1:X8} " : "cpuP1=(n/a on hw round) ")
                 // Every micro-function we processed, by octal code. This is what tells "SINTRAN
                 // never sent the restart" apart from "it sent one and we ignored it".
                 + $"msgs={St!.Servicer?.MessagesProcessed ?? 0} "
                 + $"micfu[{St!.Servicer?.MicfuHistogram() ?? "(no servicer)"}] "
                 // seen>taken means SINTRAN keeps restarting a process we never actually resume,
                 // and it cannot tell, because a declined restart is answered as a success.
                 + $"restarts={St!.Servicer?.MonitorCallRestartsTaken ?? 0}"
                 + $"/{St!.Servicer?.MonitorCallRestartsSeen ?? 0} "
                 // Which SWPDECODER paths the swapper drove. LALLOPAGE is "allocate page" - the
                 // one that would supply the page number the swapper block-moves from.
                 + $"swpfu[{St!.Servicer?.SwpfuHistogram() ?? "(no servicer)"}] "
                 // WHERE the swapper made its MON call, and what it passed. savedP localises the
                 // fatal decision inside the swapper image.
                 + $"ansP=0x{(St!.Servicer?.LastAnswerSavedP ?? 0):X8} "
                 + $"ansArgc={St!.Servicer?.LastAnswerArgCount ?? 0} "
                 + $"ansArg0=0x{(St!.Servicer?.LastAnswerArg0 ?? 0):X8} "
                 + $"ansArg1=0x{(St!.Servicer?.LastAnswerArg1 ?? 0):X8} "
                 // The per-process translation anchors loaded from the context block. PS is the
                 // process's physical-segment-table index and CED the executing domain; between
                 // them they select the capability, so a fetch that faults with PS=0 means the
                 // context block was empty, not that the tables are wrong.
                 // regs is the ND-500-typed register file; CpuRegisters above is the common base,
                 // which has no PS/CED/CAD/THA.
                 // EVERYTHING BELOW IS CpuND500-ONLY. On a hardware round the microword CpuND5000UC
                 // has none of these, so the block says so instead of printing zeros and "(none)" -
                 // a "(none)" for lastPageFault on a round that cannot report page faults is a
                 // claim that no fault happened, which is exactly the wrong thing to hand a reader
                 // whose whole question is whether faults happen.
                 + (_att == null
                    ? "\n    (PS/CED/CAD/THA, riom, page-fault and protect-violation "
                      + "fields are CpuND500-only - not available on the hardware round)"
                    : $"PS={_att.Cpu.regs.PS} CED={_att.Cpu.regs.CED} CAD={_att.Cpu.regs.CAD} "
                    // THE THREE VALUES THAT EXPLAIN A ZERO THA, printed together on purpose.
                    // THA alone cannot say WHY it is zero [standoff 161]: the DIT load is guarded
                    // on DitConfigured, the base is learned from a trap-config PHYSWR, and a wrong
                    // base reads zeros just as convincingly as no base at all. Three readings
                    // separate the cases - obsDIT=0 means the write was never recognised,
                    // ditCfg=False means the base was never declared, and both set with THA still
                    // zero means the base is wrong or the fields are not where we think.
                    + $"THA=0x{_att.Cpu.regs.THA:X8} "
                    + $"ditCfg={_att.Cpu.Registers.DitConfigured} "
                    + $"DITBASE=0x{_att.Cpu.Registers.DITBASE:X8} "
                    + $"obsDIT=0x{(St?.Servicer?.ObservedDitBase ?? 0):X8} "
                    // seen/declined and the last operands, so a zero obsDIT names its own cause:
                    // seen=0 the write never arrived, declined>0 the PST could not resolve it,
                    // seen>0 declined=0 with an off outside 0x96..0xC7 means the offsets are not
                    // what the harness's own addrA line suggests.
                    + $"pwSeen={St?.Servicer?.PhysWrSeen ?? 0} ditW={St?.Servicer?.ObservedDitWrites ?? 0} "
                    + $"pwDecl={St?.Servicer?.PhysWrDeclined ?? 0} "
                    + $"pwSeg={St?.Servicer?.LastPhysWrSegment ?? 0} "
                    + $"pwOff=0x{(St?.Servicer?.LastPhysWrOffset ?? 0):X} "
                    + $"pwDest=0x{(St?.Servicer?.LastPhysWrDest ?? 0):X8}\n"
                    + $"    riom n={_att.Cpu.RiomCount} src=0x{_att.Cpu.LastRiomSource:X8} "
                    + $"mapped=0x{_att.Cpu.LastRiomMappedByte:X8} dest=0x{_att.Cpu.LastRiomDest:X8} "
                    + $"halfwords={_att.Cpu.LastRiomHalfwords}\n"
                    + $"    lastPageFault={_att.Cpu.LastPageFault ?? "(none)"}\n"
                    + $"    lastDoubleFault={_att.Cpu.LastDoubleFault ?? "(none)"}\n"
                    + $"    lastProtectViolation={_att.Cpu.LastProtectionViolation ?? "(none)"}");
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 1: prove the SMD raw-block boot reaches "SINTRAN III RUNNING"
        // with the octobus card present (and NO 3022). Same boot path as the 3022
        // harness - this just confirms the octobus card doesn't disturb the boot.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Boot_To_SintranRunning_Octobus_DumpConsole()
        {
            bool running = RunUntil("SINTRAN III RUNNING", 300_000);
            TestContext.Out.WriteLine(Nd5000StateLine("at SINTRAN RUNNING"));
            DumpConsole("octobus-boot");
            Assert.That(running, Is.True, "expected 'SINTRAN III RUNNING' within 5 min with the octobus card present");
        }

        // ---------------------------------------------------------------------
        // FIRST `@ND-500` TIMING CAPTURE - two tests, one per real-time clock time base:
        //   MonitorFirstStart_WallRtc_Timing_Capture    "rtc" = wall, as RetroCore.exe runs
        //   MonitorFirstStart_TicksRtc_Timing_Capture   "rtc" = ticks, the headless test default
        // The time base is set through the machine's own "rtc" setting (the same one
        // "Config rtc wall|ticks" sets), not through an environment variable.
        //
        // WHAT IT MEASURES. Boot, log in, type `nd-500`, wait for the monitor prompt, `exit`,
        // type `nd-500` a second time, `exit`. For each of the two monitor starts it records
        // host wall-clock time, ND-100 clock ticks and ND-100 instructions, and it writes a
        // TIMELINE of everything observable on the octobus during the step:
        //   ND100->ST   every frame the ND-100 sends to the ND-5000 station (FrameObserved)
        //   ACCP        the station's decoded ACCP exchange log, both directions
        //   ST->ND100   every frame queued for the ND-100 card (the inbound-frame trace)
        //   IRQ         the card's input-interrupt counters (raised / IDENT-delivered /
        //               raised while the enable was clear)
        //   GIVEINT     the station's answer-interrupt counters (AnswerWritten*)
        //   MBX         every mailbox message the servicer saw and served
        //   GAP         a line for every stretch with no event longer than a quarter of an
        //               emulated second, naming where the ND-100 (PIL:PC) and the ND-5000 sat
        //   RTC         the RTC's wall-clock pacing counters across each step (NDBusRTC.PulsesDue,
        //               PulsesRaised, PulsesLostWhilePending, ...). They stay zero in ticks mode.
        //
        // WHY TWO TIME BASES. A SINTRAN wait is counted in RTC pulses. This harness builds the
        // machine with MachineEnvironment.Test, where NDBusRTC fires one pulse per 10150 clock
        // ticks however fast the host is; RetroCore.exe builds it with wall-clock pacing, one
        // pulse per 20 ms of host time. A wait of N pulses therefore costs N * 20 ms of real
        // time on RetroCore.exe and far less here. The wall test times the step the way an
        // interactive user sees it; the ticks test reports the emulated time
        // (ticks / 10150 * 20 ms) and repeats exactly from run to run.
        //
        // The samples are taken between short Run() batches on the test thread, so every event
        // that is read from a counter is stamped with the END of the batch it happened in
        // (resolution: MonBatchTicks clock ticks). Events that arrive through a callback are
        // stamped when the callback runs.
        // ---------------------------------------------------------------------

        /// <summary>Clock ticks per Run() batch while a monitor start is being timed.</summary>
        private const int MonBatchTicks = 10_000;

        /// <summary>Clock ticks per RTC pulse in deterministic mode (NDBusRTC.TICKS_DETERMINISTIC).</summary>
        private const double MonTicksPerRtcPulse = 10150.0;

        /// <summary>A stretch with no event longer than this many clock ticks gets a GAP line.</summary>
        private const long MonGapTicks = 126_875; // 12.5 RTC pulses = 0.25 emulated seconds

        private readonly List<string> _monTimeline = new List<string>();
        private readonly System.Diagnostics.Stopwatch _monWatch = new System.Diagnostics.Stopwatch();
        private long _monTicks;          // clock ticks run since the timeline was armed
        private bool _monArmed;          // callbacks record only while a step is being timed
        private volatile bool _monInRun; // true while the test thread is inside _machine.Run()
        private NDBusRTC? _monRtc;       // the machine's RTC, for its wall-clock pacing counters

        /// <summary>Append one timeline line stamped with host ms, clock ticks and instructions.</summary>
        private void MonEvent(string text)
        {
            if (!_monArmed) return;
            double ms = _monWatch.Elapsed.TotalMilliseconds;
            // Inside a Run() batch the machine's own RunTicks says how far into the batch we are.
            long ticks = Interlocked.Read(ref _monTicks) + (_monInRun ? _machine.RunTicks : 0);
            double emuS = ticks / MonTicksPerRtcPulse * 0.020;
            string line = $"{ms,10:F1} ms  emu {emuS,8:F3} s  tick {ticks,11}  thr {Environment.CurrentManagedThreadId,2}  {text}";
            lock (_monTimeline) _monTimeline.Add(line);
        }

        /// <summary>Decode an octobus frame word: octal value, control bits, station field, info byte.</summary>
        private static string MonFrameText(ushort frame)
        {
            char c = (frame & 0x8000) != 0 ? 'C' : '.';
            char b = (frame & 0x4000) != 0 ? 'B' : '.';
            char e = (frame & 0x0080) != 0 ? 'E' : '.';
            char k = (frame & 0x0040) != 0 ? 'K' : '.';
            char m = (frame & 0x0020) != 0 ? 'M' : '.';
            char s = (frame & 0x0010) != 0 ? 'S' : '.';
            return $"{System.Convert.ToString(frame, 8).PadLeft(6, '0')}B (0x{frame:X4}) [{c}{b}{e}{k}{m}{s}] st={(frame >> 8) & 0x3F} info=0x{frame & 0xFF:X2}";
        }

        private void MonOnFrame(ushort frame, byte src) => MonEvent($"ND100->ST  {MonFrameText(frame)} src={src}");

        private void MonOnMessageObserved(uint msgBase, ushort micfu)
            => MonEvent($"MBX seen   MICFU=0x{micfu:X2} {Nd500MicrocodeServicer.MicfuName(micfu)} @0x{msgBase:X8}");

        private void MonOnMessageProcessed(uint msgBase, ushort micfu)
            => MonEvent($"MBX served MICFU=0x{micfu:X2} {Nd500MicrocodeServicer.MicfuName(micfu)} @0x{msgBase:X8}");

        /// <summary>
        /// Type <paramref name="text"/> and run until one of <paramref name="markers"/> shows on the
        /// console, sampling the octobus counters after every batch. Returns the marker index or -1.
        /// </summary>
        private int MonTimedStep(string label, string text, int timeoutMs, StringBuilder summary, params string[] markers)
        {
            var st = St!;
            int from = ConsoleLength();

            // Counter values at the previous sample; a change becomes a timeline line.
            int txFrames = _octobus.TxFrameCount, txKicks = _octobus.TxKickCount;
            long irqRaised = _octobus.InputIrqRaises, irqDelivered = _octobus.InputIrqDelivered;
            long irqDisabled = _octobus.InputIrqRaisedWhileDisabled;
            long ansCalls = st.AnswerWrittenCalls, ansSent = st.AnswerWrittenFramesSent;
            int inbound = _octobus.SnapshotInboundFrames().Count;
            int accp = st.SnapshotAccpExchangeLog().Length;
            int msgs = st.Servicer.MessagesProcessed;
            int conLen = from;

            int txFrames0 = txFrames, txKicks0 = txKicks, inbound0 = inbound, msgs0 = msgs;
            long irqRaised0 = irqRaised, irqDelivered0 = irqDelivered, irqDisabled0 = irqDisabled;
            long ansCalls0 = ansCalls, ansSent0 = ansSent;
            long ticks0 = Interlocked.Read(ref _monTicks);
            ulong instr0 = RetroCore.CPU.ND100.CpuND100.DiagTotalInstructions;
            long rtcDue0 = 0, rtcRaised0 = 0, rtcLost0 = 0, rtcOff0 = 0, rtcDropped0 = 0, rtcLate0 = 0;
            if (_monRtc != null)
            {
                rtcDue0 = _monRtc.PulsesDue; rtcRaised0 = _monRtc.PulsesRaised;
                rtcLost0 = _monRtc.PulsesLostWhilePending; rtcOff0 = _monRtc.PulsesWhileInterruptOff;
                rtcDropped0 = _monRtc.PulsesDroppedByCatchupLimit; rtcLate0 = _monRtc.PulsesLate;
            }
            double ms0 = _monWatch.Elapsed.TotalMilliseconds;

            // Where both CPUs were seen since the last event, for the GAP line.
            var gapPcs = new Dictionary<uint, int>();
            long lastEventTicks = ticks0;
            int lastTimelineCount;
            lock (_monTimeline) lastTimelineCount = _monTimeline.Count;

            MonEvent($"===== {label}: typing `{text}` =====");
            Type(text);

            int hit = -1;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                _monInRun = true;
                _machine.Run(0, MonBatchTicks);
                _monInRun = false;
                long nowTicks = Interlocked.Add(ref _monTicks, _machine.RunTicks);

                uint key = ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL << 16)
                         | (uint)(RetroCore.CPU.ND100.CpuND100.DiagCurrentPC & 0xFFFF);
                int seen;
                gapPcs.TryGetValue(key, out seen);
                gapPcs[key] = seen + 1;

                // ACCP exchange and inbound frames are lists; copy them only when a counter that
                // moves with them has moved, so an idle wait costs four field reads per batch.
                if (_octobus.TxFrameCount != txFrames || st.AnswerWrittenFramesSent != ansSent
                    || _octobus.InputIrqRaises != irqRaised)
                {
                    string[] accpLog = st.SnapshotAccpExchangeLog();
                    for (int i = accp; i < accpLog.Length; i++)
                        MonEvent("ACCP       " + accpLog[i]);
                    accp = accpLog.Length;

                    var inb = _octobus.SnapshotInboundFrames();
                    for (int i = inbound; i < inb.Count; i++)
                        MonEvent($"ST->ND100  {MonFrameText(inb[i].Frame)} src={inb[i].Src} (queued for the card)");
                    inbound = inb.Count;
                }
                if (_octobus.TxFrameCount != txFrames || _octobus.TxKickCount != txKicks)
                {
                    MonEvent($"TX count   frames +{_octobus.TxFrameCount - txFrames} kicks +{_octobus.TxKickCount - txKicks}"
                           + (_octobus.TxKickCount != txKicks ? $" lastKick={MonFrameText(_octobus.TxLastKickFrame)} route={_octobus.TxLastKickRoute}" : ""));
                    txFrames = _octobus.TxFrameCount; txKicks = _octobus.TxKickCount;
                }
                if (st.AnswerWrittenCalls != ansCalls || st.AnswerWrittenFramesSent != ansSent)
                {
                    MonEvent($"GIVEINT    answers +{st.AnswerWrittenCalls - ansCalls} framesSent +{st.AnswerWrittenFramesSent - ansSent}"
                           + $" lastFrame={MonFrameText(st.AnswerWrittenLastFrame)}");
                    ansCalls = st.AnswerWrittenCalls; ansSent = st.AnswerWrittenFramesSent;
                }
                if (_octobus.InputIrqRaises != irqRaised || _octobus.InputIrqDelivered != irqDelivered
                    || _octobus.InputIrqRaisedWhileDisabled != irqDisabled)
                {
                    MonEvent($"IRQ        raised +{_octobus.InputIrqRaises - irqRaised} identDelivered +{_octobus.InputIrqDelivered - irqDelivered}"
                           + $" raisedWhileDisabled +{_octobus.InputIrqRaisedWhileDisabled - irqDisabled}");
                    irqRaised = _octobus.InputIrqRaises; irqDelivered = _octobus.InputIrqDelivered;
                    irqDisabled = _octobus.InputIrqRaisedWhileDisabled;
                }
                if (st.Servicer.MessagesProcessed != msgs)
                {
                    MonEvent($"MBX count  processed +{st.Servicer.MessagesProcessed - msgs}");
                    msgs = st.Servicer.MessagesProcessed;
                }
                int nowCon = ConsoleLength();
                if (nowCon != conLen)
                {
                    string all = ConsoleText();
                    string added = all.Substring(conLen).Replace("\r", "\\r").Replace("\n", "\\n");
                    MonEvent($"CONSOLE    \"{added}\"");
                    conLen = nowCon;
                    string window = all.Substring(from);
                    for (int i = 0; i < markers.Length && hit < 0; i++)
                        if (window.Contains(markers[i])) hit = i;
                }

                // GAP line: something was just recorded after a long quiet stretch. Insert it
                // BEFORE the lines that ended the gap so the timeline reads in order.
                int timelineCount;
                lock (_monTimeline) timelineCount = _monTimeline.Count;
                if (timelineCount != lastTimelineCount)
                {
                    long quiet = nowTicks - lastEventTicks;
                    if (quiet > MonGapTicks)
                    {
                        var top = new List<KeyValuePair<uint, int>>(gapPcs);
                        top.Sort((x, y) => y.Value.CompareTo(x.Value));
                        var sb = new StringBuilder();
                        for (int i = 0; i < top.Count && i < 5; i++)
                            sb.Append($" pil{top[i].Key >> 16}:{System.Convert.ToString(top[i].Key & 0xFFFF, 8)}B x{top[i].Value}");
                        var r5 = _att?.Cpu?.CpuRegisters;
                        string n5 = r5 != null ? $" | ND-5000 PC=0x{(uint)r5.PC:X8} stop={_att!.Cpu.StopMode}" : "";
                        string gap = $"           GAP of {quiet} ticks = {quiet / MonTicksPerRtcPulse * 0.020:F2} emulated s"
                                   + $" ({gapPcs.Count} distinct ND-100 PIL:PC samples; top:{sb}){n5}";
                        lock (_monTimeline) _monTimeline.Insert(lastTimelineCount, gap);
                        timelineCount++;
                    }
                    lastTimelineCount = timelineCount;
                    lastEventTicks = nowTicks;
                    gapPcs.Clear();
                }

                if (hit >= 0) break;
                Thread.Sleep(0);
            }

            double wallS = (_monWatch.Elapsed.TotalMilliseconds - ms0) / 1000.0;
            long dTicks = Interlocked.Read(ref _monTicks) - ticks0;
            ulong dInstr = RetroCore.CPU.ND100.CpuND100.DiagTotalInstructions - instr0;
            string verdict = hit >= 0 ? $"prompt `{markers[hit]}`" : "NO PROMPT (window expired)";
            string line =
                $"{label,-16} {verdict}: wall {wallS,7:F2} s | {dTicks} clock ticks = {dTicks / MonTicksPerRtcPulse:F0} RTC periods"
              + $" = {dTicks / MonTicksPerRtcPulse * 0.020:F2} s at 10150 ticks per 20 ms | {dInstr} ND-100 instructions\n"
              + $"{"",-16} tx frames +{_octobus.TxFrameCount - txFrames0} (kicks +{_octobus.TxKickCount - txKicks0})"
              + $" | st->nd100 frames +{_octobus.SnapshotInboundFrames().Count - inbound0}"
              + $" | input irq raised +{_octobus.InputIrqRaises - irqRaised0} identDelivered +{_octobus.InputIrqDelivered - irqDelivered0}"
              + $" raisedWhileDisabled +{_octobus.InputIrqRaisedWhileDisabled - irqDisabled0}"
              + $" | answers +{st.AnswerWrittenCalls - ansCalls0} giveintSent +{st.AnswerWrittenFramesSent - ansSent0}"
              + $" | mailbox msgs +{st.Servicer.MessagesProcessed - msgs0}"
              + $" | inbound trace holds {_octobus.SnapshotInboundFrames().Count} of 16384";
            summary.AppendLine(line);
            if (_monRtc != null)
            {
                // The step's own share of the RTC pulse counters, then the device's running totals.
                string rtcLine =
                    $"{"",-16} RTC pulses in this step: due +{_monRtc.PulsesDue - rtcDue0} raised +{_monRtc.PulsesRaised - rtcRaised0}"
                  + $" lostWhilePending +{_monRtc.PulsesLostWhilePending - rtcLost0}"
                  + $" whileInterruptOff +{_monRtc.PulsesWhileInterruptOff - rtcOff0}"
                  + $" droppedByCatchupLimit +{_monRtc.PulsesDroppedByCatchupLimit - rtcDropped0}"
                  + $" late +{_monRtc.PulsesLate - rtcLate0}"
                  + $" (step wall time / 20 ms = {wallS * 50.0:F0} pulses expected)\n"
                  + $"{"",-16} totals: {_monRtc.GetPacingReport()}";
                summary.AppendLine(rtcLine);
                MonEvent("RTC        " + _monRtc.GetPacingReport());
            }
            MonEvent($"===== {label}: {verdict} =====");
            return hit;
        }

        /// <summary>Time the first and second <c>@ND-500</c> with the real-time clock on host
        /// wall-clock time, the time base RetroCore.exe runs with.</summary>
        [Test]
        public void MonitorFirstStart_WallRtc_Timing_Capture() => RunMonitorFirstStartTiming("wall");

        /// <summary>The same capture with the real-time clock on CPU clock ticks.</summary>
        [Test]
        public void MonitorFirstStart_TicksRtc_Timing_Capture() => RunMonitorFirstStartTiming("ticks");

        private void RunMonitorFirstStartTiming(string mode)
        {
            // Select the time base through the machine's "rtc" setting, before the first Run().
            Assert.That(_machine.SetCpuConfigValue("rtc", mode), Is.True, $"the machine refused rtc = {mode}");
            Assert.That(_machine.GetCpuConfigValue("rtc"), Is.EqualTo(mode), "the rtc setting did not reach the clock device");
            bool wall = mode == "wall";
            {
                var devs = _machine.mem.GetIODevices16();
                _monRtc = null;
                for (int i = 0; i < devs.Count && _monRtc == null; i++)
                    if (devs[i] is NDBusRTC rtc) _monRtc = rtc;
                Assert.That(_monRtc, Is.Not.Null, "no NDBusRTC on the system bus");
            }
            TestContext.Out.WriteLine($"----- MONSTART TIMING: RTC pacing = {(wall ? "WALL CLOCK (one pulse per 20 ms host time)" : "TICKS (one pulse per 10150 clock ticks)")} -----");

            St!.FrameObserved += MonOnFrame;
            St!.Servicer.MessageObserved += MonOnMessageObserved;
            St!.Servicer.MessageProcessed += MonOnMessageProcessed;
            var summary = new StringBuilder();
            try
            {
                var bootSw = System.Diagnostics.Stopwatch.StartNew();
                Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");
                summary.AppendLine($"boot             wall {bootSw.ElapsedMilliseconds / 1000.0:F1} s");
                RunFor(1000);
                _machine.SerialDataOutput(ESC);
                Assert.That(RunUntilAny(ConsoleLength(), 60_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "ESC -> ENTER");
                Assert.That(TypeThenExpect("system", 60_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
                int atPw = ConsoleLength();
                Type("");   // no password on this image
                Assert.That(RunUntilAny(atPw, 60_000, "@"), Is.GreaterThanOrEqualTo(0), "empty password -> @");

                summary.AppendLine($"boot + login     {_monRtc!.GetPacingReport()}");

                _monWatch.Restart();
                Interlocked.Exchange(ref _monTicks, 0);
                _monArmed = true;

                int first = MonTimedStep("nd-500 FIRST", "nd-500", 240_000, summary, "N500:", "ND-5000:");
                if (first >= 0)
                {
                    MonTimedStep("exit (1)", "exit", 60_000, summary, "@");
                    int second = MonTimedStep("nd-500 SECOND", "nd-500", 240_000, summary, "N500:", "ND-5000:");
                    if (second >= 0)
                        MonTimedStep("exit (2)", "exit", 60_000, summary, "@");
                }
            }
            finally
            {
                _monArmed = false;
                St!.FrameObserved -= MonOnFrame;
                St!.Servicer.MessageObserved -= MonOnMessageObserved;
                St!.Servicer.MessageProcessed -= MonOnMessageProcessed;

                TestContext.Out.WriteLine("----- MONSTART TIMING SUMMARY -----");
                TestContext.Out.WriteLine(summary.ToString());
                TestContext.Out.WriteLine(Nd5000StateLine("after the timed monitor starts"));
                TestContext.Out.WriteLine("----- console -----");
                TestContext.Out.WriteLine(ConsoleText());

                var tl = new StringBuilder();
                tl.AppendLine($"# RTC pacing: {mode}. Columns: host ms since the first `nd-500` was typed, emulated seconds");
                tl.AppendLine("# (clock ticks / 10150 * 20 ms - meaningful in ticks mode only), clock ticks, managed thread id.");
                tl.AppendLine(summary.ToString());
                lock (_monTimeline)
                    for (int i = 0; i < _monTimeline.Count; i++) tl.AppendLine(_monTimeline[i]);
                try
                {
                    string dir = Path.GetDirectoryName(WorkingImagePath)!;
                    string path = Path.Combine(dir, $"monstart-timeline-{mode}.txt");
                    File.WriteAllText(path, tl.ToString());
                    TestContext.Out.WriteLine($"----- timeline: {_monTimeline.Count} lines written to {path} -----");
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine($"----- timeline NOT written: {ex.GetType().Name}: {ex.Message} -----");
                }
                lock (_monTimeline) _monTimeline.Clear();
            }
        }

        /// <summary>
        /// Write SINTRAN's initial-command chain into the booted pack, so every later boot reaches
        /// SET-AVAILABLE without an operator, and verify it by reading it back.
        /// </summary>
        /// <remarks>
        /// <para><b>The problem this removes</b></para>
        /// A telnet terminal answers SYSTEM UNAVAILABLE until SET-AVAILABLE has run, and
        /// SET-AVAILABLE has to come from the console - which on this pack accepts no input over
        /// telnet at all (measured 2026-08-27: TERMINAL 1 gives no prompt, no echo, and ignores a
        /// blind login). So nothing can drive the ND-500 ladder unattended. Setting the chain once
        /// makes every subsequent boot self-sufficient.
        ///
        /// <para><b>Why it is done from the harness and not with ndtool</b></para>
        /// The initial commands are NOT a file. They live in SINTRAN's own initial-command buffer
        /// (segment 13, S3OPCSV) and are written with the @INITIAL-COMMAND / @NEXT-INITIAL-COMMAND
        /// commands. Editing the image with a filesystem tool cannot set them.
        ///
        /// <para><b>RETROCORE_ND5000_RUNTHREAD=0 IS REQUIRED, and it is not folklore</b></para>
        /// Measured both ways on the boot-only test: with the run thread ON the harness spins at
        /// ~95% of one core and never boots (7+ minutes, no output); with it OFF the same test
        /// boots and passes in 1.2 minutes. The ND-5000 run thread starves this harness's single
        /// pump loop. RetroCore.exe is unaffected because it uses real threads - so this is a
        /// harness limitation, NOT the old "the run thread kills the console" claim, which was
        /// disproved separately. The ND-5000 does not need to execute for this test: it only types
        /// SINTRAN commands.
        ///
        /// <para><b>The chain (Ronny, 2026-08-27)</b></para>
        /// Written WITHOUT the leading @, and the whole buffer holds 256 characters - this chain is
        /// about 114, so there is room, but a longer ENTER-DIRECTORY would eat into it.
        /// (SYSTEM)LOAD-MODE:BATC must already be on the pack and must end with SET-AVAILABLE.
        /// </remarks>
        /// <summary>
        /// Record one step to a file IMMEDIATELY, so a run that gets stuck still says how far it got.
        /// </summary>
        /// <remarks>
        /// NUnit buffers TestContext.Out until the test ends. A test that stalls therefore prints
        /// nothing at all, and the step it stalled on is unknowable - which is exactly what happened
        /// on 2026-08-27: twenty minutes of a busy core with no output and no capture file. Every
        /// long-running diagnostic in this file should be doing this; this method exists so the next
        /// one can.
        /// </remarks>
        /// <param name="message">What just happened.</param>
        private static void Step(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            TestContext.Out.WriteLine(line);
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nd5000-harness-steps.log"),
                    line + Environment.NewLine);
            }
            catch (Exception)
            {
                // A progress log must never fail the run it is reporting on.
            }
        }

        /// <summary>
        /// Read the initial-command chain back WITHOUT setting it, to prove whether it survived
        /// into the disk image.
        /// </summary>
        /// <remarks>
        /// Splits two failures that look identical from the outside. After setting the chain and
        /// stopping SINTRAN cleanly, the next boot showed no ENTER-DIRECTORY, no batch output and
        /// no error. That has exactly two explanations and they need opposite fixes:
        ///   - THE CHAIN DID NOT PERSIST. Segment 13 (S3OPCSV) never reached the image, so the
        ///     booted system has an empty buffer. The fix is about writing the segment.
        ///   - THE CHAIN PERSISTED BUT DOES NOT RUN. The buffer holds it and something else stops
        ///     it executing at startup. The fix is about the execution path.
        /// This test reads the buffer on a fresh boot and says which.
        /// </remarks>
        [Test]
        public void ReadInitialCommands_DidTheChainSurviveIntoTheImage()
        {
            if (Environment.GetEnvironmentVariable("RETROCORE_READ_INITIAL_COMMANDS") != "1")
            {
                Assert.Ignore("Set RETROCORE_READ_INITIAL_COMMANDS=1 (and RETROCORE_ND5000_RUNTHREAD=0) "
                    + "to read the stored initial-command chain back.");
            }

            Step("READ: waiting for SINTRAN III RUNNING");
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot must reach SINTRAN RUNNING");

            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            int enterAt = RunUntilAny(ConsoleLength(), 30_000, "ENTER");
            Step($"READ: ENTER prompt {(enterAt >= 0 ? "seen" : "NOT SEEN")}");
            Assert.That(enterAt, Is.GreaterThanOrEqualTo(0), "no ENTER prompt - cannot log in");

            int pwAt = TypeThenExpect("system", 30_000, "PASSWORD");
            if (pwAt >= 0) { int a = ConsoleLength(); Type(""); RunUntilAny(a, 30_000, "@"); }

            int listAt = ConsoleLength();
            Type("LIST-INITIAL-COMMANDS");
            if (RunUntilAny(listAt, 30_000, "OUTPUT FILE") >= 0) Type("");   // prompts, and eats the next line
            RunUntilAny(listAt, 60_000, "@");

            string readBack = ConsoleText().Substring(System.Math.Max(0, listAt));
            Step("READ back: " + readBack.Replace("\r", " ").Replace("\n", " ").Trim());

            // Deliberately NOT asserted. This test exists to REPORT which of the two failures we
            // have, and a red X would say less than the text does.
            bool present = readBack.IndexOf("ENTER-DIRECTORY", StringComparison.OrdinalIgnoreCase) >= 0;
            Step(present
                ? "VERDICT: the chain PERSISTED into the image - so the fault is that it does not EXECUTE at startup"
                : "VERDICT: the chain did NOT persist - segment 13 never reached the image");
        }

        [Test]
        public void SetInitialCommands_SoEveryBootReachesSetAvailable()
        {
            if (Environment.GetEnvironmentVariable("RETROCORE_SET_INITIAL_COMMANDS") != "1")
            {
                Assert.Ignore("Set RETROCORE_SET_INITIAL_COMMANDS=1 (and RETROCORE_ND5000_RUNTHREAD=0) "
                    + "to write the initial-command chain into the booted pack.");
            }

            // PROGRESS MUST BE VISIBLE WHILE THE TEST RUNS, not only if it finishes.
            // TestContext.Out is buffered until the test ends, so a run that gets stuck partway
            // prints NOTHING and there is no way to tell which step it stopped on - measured
            // 2026-08-27: twenty minutes, one core busy, no output and no capture file, and the
            // step it died on was unknowable. This writes each step to a file the moment it
            // happens, so a stuck run still says how far it got.
            Step("BOOT: waiting for SINTRAN III RUNNING");
            bool booted = RunUntil("SINTRAN III RUNNING", 300_000);
            Step($"BOOT: {(booted ? "OK" : "TIMED OUT")}");
            Assert.That(booted, Is.True,
                "boot must reach 'SINTRAN III RUNNING' before anything can be typed");

            // Log in as SYSTEM. ESC first, or SINTRAN does not prompt at all.
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Step("LOGIN: sent ESC, waiting for ENTER prompt");
            int enterAt = RunUntilAny(ConsoleLength(), 30_000, "ENTER");
            Step($"LOGIN: ENTER prompt {(enterAt >= 0 ? "seen" : "NOT SEEN - console is not accepting input")}");
            Assert.That(enterAt, Is.GreaterThanOrEqualTo(0), "no ENTER prompt - cannot log in");

            int pwAt = TypeThenExpect("system", 30_000, "PASSWORD");
            Step($"LOGIN: PASSWORD prompt {(pwAt >= 0 ? "seen" : "not seen")}");
            if (pwAt >= 0)
            {
                int a = ConsoleLength();
                Type("");                       // blank password
                RunUntilAny(a, 30_000, "@");
            }
            Step("LOGIN: done");

            // The chain. INITIAL-COMMAND sets the FIRST one and the manual requires it to be
            // ENTER-DIRECTORY; NEXT-INITIAL-COMMAND appends the rest.
            // THE COMMAND LINE IS LIMITED TO 72 CHARACTERS, and going over does not fail - it
            // TRUNCATES AND WAITS. Measured 2026-08-27: the full form
            //     NEXT-INITIAL-COMMAND APPEND-BATCH,1,(SYSTEM)LOAD-MODE:BATC,SYSTEM-OUTPUT-1
            // is 74 characters, and the console echoed exactly 72 of them - ending at
            // "SYSTEM-OUTPUT" with the closing "-1" and the carriage return never delivered. So
            // SINTRAN sat waiting for the rest of a line it had already cut, no error, no prompt,
            // just silence until the 60-second timeout. The first three lines are all under 72 and
            // returned in well under a second, which is what made the fourth stand out.
            //
            // Shortened by ABBREVIATING THE COMMAND NAME - SINTRAN matches commands on an
            // unambiguous character prefix, and "NEXT-INITIAL-C" can only be
            // NEXT-INITIAL-COMMAND. That brings the line to 68 characters while leaving the
            // STORED argument complete, which is what actually matters: the initial-command buffer
            // must hold the full APPEND-BATCH line or the boot chain will not find LOAD-MODE:BATC.
            //
            // (The 256-character buffer limit xmsg-97 warned about is a DIFFERENT limit and is not
            // the problem here - the whole chain is about 114 characters.)
            // EXPERIMENT 2026-08-27, single variable: FULL command name where it fits.
            //
            // After a clean stop-system and a reboot, LIST-INITIAL-COMMANDS returned ONLY
            //     ENTER-DIRECTORY PACK-ONE DISC-75MB-1 0
            // - line 1, set with the FULL "INITIAL-COMMAND" name. The three lines set with the
            // abbreviated "NEXT-INITIAL-C" were gone, even though all four read back correctly
            // BEFORE the shutdown. So the abbreviation is the one thing that differs between what
            // persisted and what did not.
            //
            // Lines 2 and 3 now use the full name (39 and 26 characters, both well under the
            // 72-character truncation limit). Line 4 is LEFT ABBREVIATED on purpose: the full form
            // is 74 characters and would be truncated, and keeping it abbreviated makes this a
            // clean one-variable test. If 2 and 3 now survive the reboot and 4 still does not, the
            // abbreviation is confirmed as the cause and line 4 gets fixed by shortening its
            // ARGUMENT instead - e.g. dropping the "(SYSTEM)" prefix, which saves 8 characters and
            // brings the full-name form to 66.
            // ONE LINE, BECAUSE ONLY ONE LINE SURVIVES.
            //
            // Measured across two experiments: INITIAL-COMMAND persists a reboot, every
            // NEXT-INITIAL-COMMAND line is lost - not because of the abbreviation (retested with
            // full names), not the 72-character limit (those lines are 26-39 characters), and not
            // a missing clean shutdown (@STOP-SYSTEM to OPCOM/HALT changed nothing). All four read
            // back correctly while the system is up and only the first one is there after a boot.
            //
            // So stop fighting it and put the whole job in the slot that works. A MODE file is a
            // sequence of SINTRAN commands, and (SYSTEM)LOAD-MODE:BATC already ends with
            // @SET-AVAILABLE - which is the only thing this chain has to achieve. 45 characters,
            // comfortably under the truncation limit.
            string[] chain =
            {
                "INITIAL-COMMAND MODE (SYSTEM)LOAD-MODE:BATC,,",
            };

            for (int i = 0; i < chain.Length; i++)
            {
                Assert.That(chain[i].Length, Is.LessThanOrEqualTo(72),
                    $"chain[{i}] is {chain[i].Length} characters - SINTRAN truncates at 72 and then "
                    + "WAITS rather than complaining, so an over-length line hangs the boot silently");
            }

            for (int i = 0; i < chain.Length; i++)
            {
                Step($"CHAIN[{i}] sending: {chain[i]}");
                int at = ConsoleLength();
                Type(chain[i]);
                int back = RunUntilAny(at, 60_000, "@");

                // LOG WHAT SINTRAN ACTUALLY SAID, not just whether a prompt came back. A command
                // that stops without returning "@" is usually WAITING FOR AN ANSWER - SINTRAN
                // prompts for a missing parameter and sits there - and the prompt text names what
                // it wants. Without this the only information is "timed out", which does not say
                // whether the command was rejected, half-accepted, or is still asking a question.
                string said = ConsoleText().Substring(System.Math.Min(at, ConsoleText().Length))
                                           .Replace("\r", " ").Replace("\n", " ").Trim();
                if (said.Length > 200) said = said.Substring(said.Length - 200);
                Step($"CHAIN[{i}] prompt {(back >= 0 ? "returned" : "TIMED OUT")} | console: {said}");
            }

            // READ IT BACK. This is the whole point of doing it here rather than hoping: a typo in
            // the buffer costs a nine-minute boot to discover otherwise, and a chain that stored
            // wrong fails by doing nothing rather than by complaining.
            // LIST-INITIAL-COMMANDS PROMPTS FOR "OUTPUT FILE:" AND SWALLOWS THE NEXT LINE.
            // Measured 2026-08-27: sending it bare captured only
            //     LIST-INITIAL-COMMANDS
            //     OUTPUT FILE:
            // and the listing itself never arrived, so the read-back looked like an empty chain
            // when the chain had actually stored. That is the THIRD command in this project found
            // to prompt for a parameter and eat the following line - LIST-DIRECTORIES-ENTERED and
            // ENTER-DIRECTORY were the others - and every time it looks like the command silently
            // did nothing.
            //
            // Answer the prompt with an empty line, which selects the terminal.
            Step("LIST: sending LIST-INITIAL-COMMANDS");
            int listAt = ConsoleLength();
            Type("LIST-INITIAL-COMMANDS");
            int outAt = RunUntilAny(listAt, 30_000, "OUTPUT FILE");
            if (outAt >= 0)
            {
                Step("LIST: answering the OUTPUT FILE prompt with an empty line (terminal)");
                Type("");
            }
            RunUntilAny(listAt, 60_000, "@");

            string readBack = ConsoleText().Substring(System.Math.Max(0, listAt));
            TestContext.Out.WriteLine("----- LIST-INITIAL-COMMANDS -----");
            TestContext.Out.WriteLine(readBack);

            // Put the machine's own answer in the step log too, so a failure here is diagnosable
            // from the step file alone rather than only from a detailed test log.
            Step("LIST read-back: " + readBack.Replace("\r", " ").Replace("\n", " ").Trim());

            DumpConsole("initial-commands");

            // SHUT SINTRAN DOWN CLEANLY, or the chain may never reach the image.
            //
            // The initial commands are not a file - they live in system segment 13 (S3OPCSV).
            // Setting them changes the RUNNING system; whether that reaches the disk is a separate
            // question, and every earlier run here ended by KILLING the process. Measured
            // 2026-08-27: the chain read back correctly from the running system, and the very next
            // boot of the same image showed no ENTER-DIRECTORY, no batch output and no error - the
            // chain simply was not there. A killed emulator is a power cut, and a power cut is not
            // a save.
            //
            // @STOP-SYSTEM is the supported way down (ND-60.128.5: "All hardware registers are
            // saved before the system goes into stop mode", SYSTEM only, name may NOT be
            // abbreviated - which is why this one line is spelled out in full despite the 72-char
            // limit that bit the chain above).
            //
            // "Stopped" is NOT a console string: SINTRAN hands over to the power-fail handler on
            // level 14, which stops the processor, and the harness models that as the OPCOM/HALT
            // run state. RunUntilStopped is what reads it.
            Step("SHUTDOWN: sending stop-system");
            int stopAt = ConsoleLength();
            Type("stop-system");
            bool stoppedCleanly = RunUntilStopped(30_000) >= 0;
            Step($"SHUTDOWN: {(stoppedCleanly ? "stopped cleanly (OPCOM/HALT)" : "DID NOT REACH STOP STATE")}"
                + " | console: "
                + ConsoleText().Substring(System.Math.Min(stopAt, ConsoleText().Length))
                              .Replace("\r", " ").Replace("\n", " ").Trim());

            // Assert on what the MACHINE reports it stored, not on what we sent.
            Assert.That(readBack, Does.Contain("ENTER-DIRECTORY").IgnoreCase,
                "the first initial command must be ENTER-DIRECTORY - the manual requires it, and a "
                + "chain that did not store shows up here as an empty list, not as an error");
            Assert.That(readBack, Does.Contain("LOAD-MODE").IgnoreCase,
                "the APPEND-BATCH line naming (SYSTEM)LOAD-MODE:BATC must be present, or nothing "
                + "will ever run SET-AVAILABLE");
        }

        // ─────────────────────────────────────────────────────────────────────
        // NLL FLOPPY MILESTONE: can SINTRAN even SEE the 210319 distribution floppy?
        //
        // Run with BOTH:
        //     RETROCORE_NLL_FLOPPY=1        attach the floppy on FD0
        //     RETROCORE_ND5000_RUNTHREAD=0  or the ND-100 console is dead and nothing can be typed
        //
        // This deliberately stops at ENTER-DIRECTORY + LIST-FILES. It does NOT install anything.
        // The point is to settle, one way or the other, the 2026-07-19 claim that mounting this
        // floppy crashes SINTRAN boot - because if it still crashes, every install route that
        // goes through the running OS is dead and that has to be known before writing more steps.
        //
        // Procedure per E:\Dev\Ronny\NDInsight\Installation\ND500-PROGRAM-INSTALL-LINKAGE-LOADER-210319.md
        // section 5.0: ENTER-DIRECTORY prompts for DIRECTORY NAME (empty CR - taken from the
        // floppy label), DEVICE NAME (FLOPPY-DISC-1), DEVICE UNIT (0).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void NllFloppy_EnterDirectory_ListFiles_Capture()
        {
            if (Environment.GetEnvironmentVariable("RETROCORE_NLL_FLOPPY") != "1")
                Assert.Ignore("Set RETROCORE_NLL_FLOPPY=1 (and RETROCORE_ND5000_RUNTHREAD=0) to run the NLL floppy probe.");

            // Surviving boot AT ALL with the floppy attached is the first result this test exists
            // to produce - assert it explicitly so a crash/stall here is unambiguous.
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "boot reached 'SINTRAN III RUNNING' WITH the NLL floppy attached on FD0");
            TestContext.Out.WriteLine("----- BOOT SURVIVED with the NLL floppy attached -----");

            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            int enterAt = RunUntilAny(ConsoleLength(), 30_000, "ENTER");
            TestContext.Out.WriteLine($"----- ESC -> ENTER: {(enterAt >= 0 ? "OK" : "STALL")} -----");
            if (enterAt < 0) { DumpConsole("nllfloppy-no-login"); Assert.Pass("captured: no login prompt"); }

            int pwAt = TypeThenExpect("system", 30_000, "PASSWORD");
            if (pwAt >= 0) { int a = ConsoleLength(); Type(""); RunUntilAny(a, 30_000, "@"); }

            // ENTER-DIRECTORY, ONE-LINE FORM with the directory name given EXPLICITLY:
            //     @ENTER-DIRECTORY 210523G FLOPPY-DISC-1 0
            // (Reference-Manuals\ND-210523G_Test_Programs_for_ND-100_110_120__ND_Software_Library.md
            // lines 924 and 963 - a real ND floppy product doing exactly this.)
            //
            // A first attempt answered the DIRECTORY NAME prompt with an empty CR, on the theory
            // that the name would be taken from the volume label. ENTER-DIRECTORY then returned to
            // "@" with no error, but LIST-FILES on the directory gave NO SUCH FILE NAME - i.e. it
            // silently did not enter anything useful. Name it explicitly.
            // BEST FORM (Ronny 2026-07-28): "enter-dir,,f-d-1,0"
            //   - command and device abbreviated (SINTRAN matches on character PREFIX)
            //   - directory name SKIPPED with an empty positional, so it is taken from the
            //     floppy's own volume label. That is what makes this media-independent: no
            //     hard-coded "210319H02-XX-01D" to get wrong for the next product floppy.
            // NOTE the difference that actually matters: skipping the name as a POSITIONAL works,
            // while answering the interactive "DIRECTORY NAME:" prompt with a bare CR does NOT -
            // that returned to "@" with no error and entered nothing, and the failure only showed
            // up later as NO SUCH FILE NAME from LIST-FILES.
            int at1 = ConsoleLength();
            Type("enter-dir,,f-d-1,0");
            RunUntilAny(at1, 60_000, "@");
            TestContext.Out.WriteLine("----- ENTER-DIRECTORY transcript -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, at1)));

            // LIST-DIRECTORIES-ENTERED takes <directory name> <output file> (ND-60.050.06 SINTRAN
            // III Users Guide, section 6.2.3). It is NOT a bare command - the first run typed it
            // alone, it prompted "DIRECTORY NAME:", and the NEXT command line was swallowed as the
            // answer. The manual's own example skips both parameters with commas:
            //     @LIST-DIRECTORIES-ENTERED,,LINE-PRINTER
            // Expect: DIR INDEX nn : FLOPPY-DISC-1 UNIT 0 : 210319H02-XX-01D
            int at2 = ConsoleLength();
            Type("list-directories-entered,,terminal");
            RunUntilAny(at2, 30_000, "@");
            TestContext.Out.WriteLine("----- LIST-DIRECTORIES-ENTERED -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, at2)));

            // The payoff: can SINTRAN read the floppy's directory? LIST-FILES prompts
            // "OUTPUT FILE:" - answer with an empty CR to list to the terminal.
            int at3 = ConsoleLength();
            Type("list-files (210319H02-XX-01D:FLOPPY-USER)");
            RunUntilAny(at3, 30_000, "OUTPUT FILE", "@");
            Type("");
            RunUntilAny(ConsoleLength(), 30_000, "@");
            TestContext.Out.WriteLine("----- LIST-FILES on the floppy -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, at3)));

            DumpConsole("nllfloppy");
            Assert.Pass("captured - see the transcript for whether SINTRAN can read the NLL floppy");
        }

        // ─────────────────────────────────────────────────────────────────────
        // INSTALL the ND-500 LINKAGE-LOADER (product 210319) from the distribution floppy.
        //
        // Run with:  RETROCORE_NLL_FLOPPY=1  RETROCORE_ND5000_RUNTHREAD=0
        //
        // Route B from
        // E:\Dev\Ronny\NDInsight\Installation\ND500-PROGRAM-INSTALL-LINKAGE-LOADER-210319.md
        // section 5.2 - the recovery path, chosen because this pack's Route A install already
        // failed silently at module 4: (UTILITY)LINKAGE-LOAD-H02:UTIL and the (SYSTEM) installer
        // leftovers are present but DOMAIN-USER has ZERO files.
        //
        // The floppy carries a complete runnable NLL (DESCRIPTION-FILE:DESC + :PSEG/:DSEG/:LINK),
        // so NLL is started FROM the floppy and told to copy itself onto the disk.
        //
        // Logged in as SYSTEM deliberately: COPY-DOMAIN with a quoted destination always lands on
        // the CURRENT user (no user prefix allowed on it), and domains owned by SYSTEM are found
        // automatically for every user - which avoids needing DEFINE-STANDARD-DOMAIN at all, and
        // therefore avoids the cold-start persistence problem (the standard-domain table is a
        // Monitor run-time table that does not survive a restart; the segment FILES do).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void NllFloppy_InstallLinkageLoader_RouteB_Capture()
        {
            if (Environment.GetEnvironmentVariable("RETROCORE_NLL_FLOPPY") != "1")
                Assert.Ignore("Set RETROCORE_NLL_FLOPPY=1 (and RETROCORE_ND5000_RUNTHREAD=0) to run the NLL install.");

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "ESC -> ENTER");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");   // no password on this image
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty password -> @");

            // SET-AVAILABLE, AFTER login and BEFORE @ND-500 (Ronny, 2026-07-31). Without it the
            // ND-500 side does not come available, so every earlier ND-500 result gathered from
            // this test - including the "ACCP was terminated" banner and the Loading Swapper
            // stall - was taken from a machine that had not been made available first.
            Step500("set-avail", 60_000, "@");

            // --- THE SWAP FILE MUST BE MADE HERE, IN THIS TEST, BEFORE ANY DOMAIN IS LOADED ---
            //
            // WHY THIS BLOCK EXISTS (measured 2026-08-28, three independent facts):
            //
            //  1. The SOURCE pack has NO swapping space. Enumerated with the ndfs Python library
            //     against F:\ND\SINTRAN-L - 2026\HDD\BIGDISK0-L.IMG (volume PACK-ONE): the ONLY
            //     objects whose name contains "SWAP" are (SYSTEM)SWAPPER-K:PSEG and :DSEG - the
            //     swapper's own CODE. There is not one :SWAP file on the pack.
            //
            //  2. Setup() restores the pristine pack before EVERY test - EnsureWorkingCopy() ends
            //     in File.Copy(source, WorkingImagePath, overwrite: true). So a swap file created
            //     by Nd500SwapFile_CreateAndDefine_Capture is DESTROYED before this test starts.
            //     Running that test first cannot help this one; the isolation that makes the
            //     harness trustworthy is exactly what makes the swap file non-inheritable.
            //
            //  3. Without swapping space RECOVER-DOMAIN cannot load anything. Measured on the
            //     sibling test: "> Allocating memory - 7110B pages" then "SWAPPING SPACE NOT
            //     AVAILABLE" = SINTRAN error 553.
            //
            // Those three together explain the whole symptom this test used to show: recover-domain
            // and copy-domain both reported STALL and 3.5 MB of log held no "Nll:" and no
            // "ND-Linkage-Loader". The loader was never reached, so nothing about the loader - or
            // about the ND-5000's 7+9+11 page-table split - could be concluded from those runs.
            //
            // Sequence and sizes are lifted from Nd500SwapFile_CreateAndDefine_Capture below,
            // where each step was measured; see its comments for why GIVE-USER-SPACE comes first
            // (CREATE-FILE answered "NO MORE PAGES AVAILABLE FOR THIS USER" without it) and why
            // the page count is non-zero (that is what makes the file CONTIGUOUS, which a swap
            // file must be). GIVE-USER-SPACE ADDS to the user's space - it is not a set.
            Step500("give-user-space system 8000", 60_000, "@");
            int atCf = ConsoleLength();
            Type("create-file swap-file-0:swap");
            RunUntilAny(atCf, 30_000, "PAGES", "@");
            Step500("5000", 120_000, "@");
            TestContext.Out.WriteLine("----- CREATE-FILE swap-file-0:swap -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atCf)));

            // Mount the floppy directory. Name skipped as a POSITIONAL so it comes from the
            // volume label - see NllFloppy_EnterDirectory_ListFiles_Capture for why the prompt
            // form fails silently here.
            //
            // NOT CHANGED to the short "210319H02", though the domain's own description file
            // names that form (VERIFIED in the raw floppy image: 0x0CD8C5
            // "(210319H02:FLOPPY-USER)LINKAGE-LOAD-H02", 0x0CD805 SCRATCH-SEG-01, 0x0CF801 the
            // bare directory - all three SHORT; the ONLY occurrence of the long
            // "210319H02-XX-01D" is at 0x0007E0, the NDFS volume label in the master block).
            // Passing the short name is pointless here: Nd500SwapFile_CreateAndDefine_Capture
            // MEASURED that ENTER-DIRECTORY IGNORES the supplied name and mounts under the label
            // regardless. Whether the short reference still resolves by SINTRAN's prefix matching
            // is an OPEN question that test was written to answer - do not pre-judge it here.
            Step500("enter-dir,,f-d-1,0", 60_000, "@");
            Step500("list-directories-entered,,terminal", 30_000, "@");

            // Into the ND-500 monitor, then run NLL straight off the floppy.
            int atNd5 = ConsoleLength();
            Type("nd-500");
            int nd5 = RunUntilAny(atNd5, 60_000, "N500:", "ND-5000:");
            TestContext.Out.WriteLine($"----- @nd-500 ({(nd5 >= 0 ? "OK" : "STALL")}) -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atNd5)));
            if (nd5 < 0) { DumpConsole("nll-install-no-monitor"); Assert.Pass("captured: ND-500 monitor did not answer"); }

            // RECOVER-DOMAIN starts NLL from the floppy copy -> prompt becomes "Nll:".
            //
            // CASE MATTERS AND THIS WAS WRONG UNTIL 2026-08-28: every marker here said "NLL:",
            // and Step500 matches with ConsoleText().Contains(marker) - ORDINAL and
            // CASE-SENSITIVE - so it could never fire on a healthy run and each step burned its
            // whole timeout.
            //
            // READ OUT OF THE SHIPPED BINARY, not from the manual. The DSEG at
            // D:\ND\500\linkage-loader\linkage-load-h02.dseg is even-parity text; mask each
            // byte with 0x7F and the strings are plain:
            //     0x0046F0  'ND-Linkage-Loader -  H.02'   the banner
            //     0x00472F  'Nll entered:'
            //     0x004770  'Nll: '                       THE PROMPT
            //     0x00DB04  'CC NLL CC'                   the ONLY uppercase NLL - a command token
            // Uppercase "NLL:" is the D-era spelling from ND-60.136.04A; H.02 changed the case.
            // Same class this project keeps hitting: a marker that was a GUESS about what a
            // program prints, while the program sat on disk waiting to be read.
            // Reported by the ND-500 session; verified here against the bytes before changing it.
            // Tell the monitor about the swap file created above, BEFORE asking it to load a
            // domain. DEFINE-SWAP-FILE prompts for the file name, so the name goes on its own
            // line. Without this the file exists but the ND-500 does not know it does, and
            // RECOVER-DOMAIN still answers SWAPPING SPACE NOT AVAILABLE.
            int atDef = ConsoleLength();
            Type("define-swap-file");
            RunUntilAny(atDef, 60_000, "name", "NAME", "N500:", "ND-5000:");
            Step500("swap-file-0", 120_000, "N500:", "ND-5000:");
            TestContext.Out.WriteLine("----- DEFINE-SWAP-FILE -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atDef)));

            Step500("recover-domain (210319H02-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02", 120_000, "Nll:", "N500:");

            // COPY-DOMAIN: quoted destination, no user prefix - lands on SYSTEM (current user).
            Step500("copy-domain (210319H02-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02,\"LINKAGE-LOAD-H02\"", 180_000, "Nll:", "N500:");
            Step500("list-domain", 60_000, "Nll:", "N500:");
            Step500("exit", 30_000, "N500:", "@");

            // Prove the LOCAL copy runs with the floppy no longer involved.
            Step500("linkage-load-h02", 120_000, "Nll:", "N500:", "@");
            Step500("exit", 30_000, "N500:", "@");
            Step500("exit", 30_000, "@");

            // THE VERIFICATION THAT MATTERS. The doc is explicit: do not trust a success message,
            // list the files. An empty listing means the copy silently did nothing - which is
            // precisely how this pack got into its half-installed state.
            Step500("list-files (SYSTEM)LINKAGE", 30_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            DumpConsole("nll-install");
            Assert.Pass("captured - see the transcript for whether LINKAGE-LOAD-H02 landed on (SYSTEM)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // CONVERT-DOM on the ND-5000 MICROCODE (octobus), per Ronny 2026-09-13.
        //
        // Run the SAME failing convert (dest WPD-CONV <- source (DOMAIN-USER)WP-DUMMY-ENCRYPT)
        // that NSPs on the classic 3022/macro lane, on the CpuND5000UC microword engine, to LOG
        // how the ND-5000 microcode sets up the fresh output's page descriptor from the connect
        // mailbox message - the ground-truth field interpretation to diff against the macro
        // (SWAPPER-K01), which reads STATE=0xA from mailbox offset 0o36 and DECLINES allocation
        // at the grow-gate -> NO SUCH PAGE. The macro empirically never allocates (LALLOPAGE=0x
        // across the whole convert); the crux is whether the microcode ALLOCATES for an unbacked
        // writable fault (=> macro lacks that path) or also declines (=> output must be pre-backed).
        //
        // PACK: needs the ND-5000 CONTROL-STORE (262144B) AND convert-dom-a03 +
        // (DOMAIN-USER)WP-DUMMY-ENCRYPT + SWAP-FILE + DESCRIPTION-FILE. Built as
        // D:\BIGDISK0-L-CONVDOM-CS5000.IMG (ndtool: ND-5000 store onto a copy of CONVDOM-REG).
        // Point the harness at it with RETROCORE_ND5000_PACK.
        //
        // KNOWN RISK (surfaced to Ronny, he chose to proceed): the octobus place-domain has
        // historically STALLED after "> Loading Swapper" (2026-08-29), before any output connect.
        // If it stalls, the transcript + the "DESCRIPTORS at FN:=0xA" microcode dumps up to the
        // stall ARE the finding; reaching the exact psn14/STATE-0xA output connect needs
        // place-domain to complete (microword swapper rungs).
        //
        // Run with: RETROCORE_ND5000_CONVDOM=1 RETROCORE_ND5000_PACK=D:\BIGDISK0-L-CONVDOM-CS5000.IMG
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd5000Octobus_ConvertDom_MicrocodeConnect_Capture()
        {
            if (Environment.GetEnvironmentVariable("RETROCORE_ND5000_CONVDOM") != "1")
                Assert.Ignore("Set RETROCORE_ND5000_CONVDOM=1 (and RETROCORE_ND5000_PACK=<CS5000 pack>) to run the microcode convert probe.");

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "ESC -> ENTER");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");   // no password on this image
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty password -> @");

            // SET-AVAILABLE before @ND-500 (Ronny 2026-07-31) or the ND-500 side never comes up.
            Step500("set-avail", 60_000, "@");

            // Enter the ND-500/5000 monitor.
            int atMon = ConsoleLength();
            Type("nd-500");
            int mon = RunUntilAny(atMon, 120_000, "N500:", "ND-5000:");
            TestContext.Out.WriteLine($"----- @nd-500 monitor: {(mon >= 0 ? "OK" : "STALL")} -----");
            if (mon < 0) { DumpConsole("octobus-convdom-no-monitor"); Assert.Pass("captured: ND-500 monitor did not answer"); }

            // The pack carries SWAP-FILE-0:SWAP, but the DEFINITION does not survive a cold start.
            Type("define-swap-file");
            Step500("swap-file-0", 120_000, "N500:", "ND-5000:");

            // Place the converter. Wide markers: the historical stall shows up as no prompt return.
            int atPlace = ConsoleLength();
            Type("place-domain convert-dom-a03");
            RunUntilAny(atPlace, 300_000, "N500:", "ND-5000:", "NO SUCH", "ERROR", "Allocating");
            TestContext.Out.WriteLine("----- PLACE-DOMAIN convert-dom-a03 -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atPlace)));

            // Run it, feeding the convert command line (DEST first, SOURCE second) as type-ahead.
            int atRun = ConsoleLength();
            Type("run");
            RunFor(500);
            Type("WPD-CONV (DOMAIN-USER)WP-DUMMY-ENCRYPT");
            RunUntilAny(atRun, 300_000, "Convert Domain", "NO SUCH PAGE", "Finished", ">> Converting", "N500:", "ND-5000:");
            TestContext.Out.WriteLine("----- RUN convert (WPD-CONV <- (DOMAIN-USER)WP-DUMMY-ENCRYPT) -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atRun)));

            // The microcode's descriptor view: the "DESCRIPTORS at FN:=0xA (microword, through
            // CpuND5000UC translation)" rows accumulate in _uwValueWatch during the run. Dump them
            // so we can compare the microcode's per-PSN STATE against the macro's read.
            lock (_uwValueWatch)
            {
                TestContext.Out.WriteLine($"----- MICROCODE VALUE-WATCH ({_uwValueWatch.Count} rows) -----");
                for (int i = 0; i < _uwValueWatch.Count; i++)
                    TestContext.Out.WriteLine(_uwValueWatch[i]);
            }

            DumpConsole("octobus-convdom");
            Assert.Pass("captured - transcript + microcode descriptor dumps show how the ND-5000 microcode sets up (or declines) the fresh output's page");
        }

        // ─────────────────────────────────────────────────────────────────────
        // ND-500 SWAP FILE - the thing RECOVER-DOMAIN is actually missing.
        //
        // Run with:  RETROCORE_NLL_FLOPPY=1  RETROCORE_ND5000_RUNTHREAD=1
        //
        // WHY THIS EXISTS (measured 2026-07-31): once @SET-AVAIL was added before @ND-500,
        // RECOVER-DOMAIN stopped stalling at "Loading Swapper" and got all the way to
        //     > Allocating memory - 7110B pages
        //     SWAPPING SPACE NOT AVAILABLE
        // That is SINTRAN error 553 "Swapping space not available" (Developer\MON\Monitor
        // Calls.md line 26481) - the ND-500 has no swap file on this pack, so no domain can
        // ever be loaded, and the LINKAGE-LOADER install cannot proceed.
        //
        // Procedure per ND-30.003.007 EN SINTRAN III System Supervisor section 3.3.9
        // ("ND-500 Swap files (ADVANCED)", pages 123-124):
        //     @CREATE-FILE SWAP-FILE-1:SWAP
        //     NUMBER OF PAGES: 2000
        //     @ND-500-MONITOR
        //     N500: DEFINE-SWAP-FILE
        //     File name: SWAP-FILE-1
        //     N500: LIST-SWAP-FILE-INFO
        //     Swap file number: 1
        // Conventional names are SWAP-FILE-0:SWAP .. SWAP-FILE-3:SWAP, the file must be
        // CONTIGUOUS, and SYSTEM must be able to read and write it. The manual also says the
        // ND-500 must be restarted before the swapper picks up a new swapping file.
        //
        // SIZE: the domain asked for 7110B pages = 3656 decimal, and the manual's guidance is
        // 5000-10000 pages for a medium system. 5000 pages is comfortably above what this
        // domain needs and is 10MB on a 75MB pack.
        //
        // This is a CAPTURE, not a pass/fail gate: what matters is the transcript showing
        // whether the file was created, accepted by DEFINE-SWAP-FILE, and then honoured.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Nd500SwapFile_CreateAndDefine_Capture()
        {
            if (Environment.GetEnvironmentVariable("RETROCORE_NLL_FLOPPY") != "1")
                Assert.Ignore("Set RETROCORE_NLL_FLOPPY=1 (and RETROCORE_ND5000_RUNTHREAD=1) to run the swap-file setup.");

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "ESC -> ENTER");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");   // no password on this image
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty password -> @");

            Step500("set-avail", 60_000, "@");

            // What is there already? A swap file may exist and simply not be defined, in which
            // case CREATE-FILE would fail on the name and that failure would be the real news.
            Step500("list-files (SYSTEM)SWAP-FILE", 30_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            // SYSTEM's file space has to be big enough BEFORE the file is created. Measured
            // 2026-07-31: CREATE-FILE at 5000 pages answered "NO MORE PAGES AVAILABLE FOR THIS
            // USER", which ND-30.003.007 COMMENTS 12 defines as "no more free pages for a user
            // area", fixed with @GIVE-USER-SPACE. The manual's own installation walkthrough uses
            // "@GIVE-USER-SPACE SYSTEM 15000"; 8000 is asked for here because the swap file only
            // needs 5000 and a smaller ask is less likely to hit "not enough unreserved pages in
            // the directory" on this 75MB pack.
            //
            // Note GIVE-USER-SPACE ADDS to whatever the user already has - it is not a set.
            Step500("list-users,,terminal", 60_000, "@");
            Step500("give-user-space system 8000", 60_000, "@");

            // CREATE-FILE prompts "NUMBER OF PAGES:" - a NON-ZERO answer is what makes the file
            // contiguous, which the swap file must be. Unquoted name, per this pack's habit.
            int atCf = ConsoleLength();
            Type("create-file swap-file-0:swap");
            RunUntilAny(atCf, 30_000, "PAGES", "@");
            Step500("5000", 120_000, "@");
            TestContext.Out.WriteLine("----- CREATE-FILE swap-file-0:swap -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atCf)));

            // Confirm it landed before telling the monitor about it.
            Step500("list-files (SYSTEM)SWAP-FILE", 30_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            // Mount the floppy BEFORE entering the monitor, so the whole ND-500 side happens in
            // ONE monitor session. The previous shape did define-swap-file, exited, entered the
            // directory, and re-entered @ND-500 - and that re-entry redid the entire control
            // store + swapper bring-up, which muddies what the swap file actually changed.
            //
            // ENTER THE DIRECTORY AS "210319H02", NOT FROM THE VOLUME LABEL (2026-07-31).
            //
            // The label is "210319H02-XX-01D", but ND wrote the SHORT form into the domain's own
            // description file - verified in the raw floppy image:
            //     @0CD8C5  (210319H02:FLOPPY-USER)LINKAGE-LOAD-H02'
            //     @0CD805  (210319H02:FLOPPY-USER)SCRATCH-SEG-01'
            //     @0007E0  210319H02-XX-01D          <- the volume label, 1 occurrence
            // Skipping the name as a positional takes it FROM THE LABEL, so the directory mounts
            // as "210319H02-XX-01D" while every internal segment reference names "210319H02" -
            // and the :PSEG/:DSEG opens then fail against a directory that does not exist. That is
            // why the floppy was never bulk-read and the swap file stayed virgin.
            //
            // Measured: MON 50 opened "(210319H02-XX-01D:FLOPPY-USER)LINKAGE-LOAD-H02" (full name,
            // built by the monitor from the command line) but "(210319H02:FLOPPY-USER)
            // LINKAGE-LOAD-H02:PSEG" (short name, read out of the description file).
            //
            // NOTE this contradicts the "skip the name so it is media-independent" advice on the
            // sibling test: that only holds while the label and the internal references agree.
            Step500("enter-dir 210319H02,f-d-1,0", 60_000, "@");

            // PROVE the mount, do not assume it. ENTER-DIRECTORY returning to "@" with no error
            // is NOT evidence it entered anything useful - the sibling test's own comment records
            // exactly that trap, where the failure only surfaced later as NO SUCH FILE NAME. This
            // prints "DIR INDEX nn : FLOPPY-DISC-1 UNIT 0 : <name>", so the name the directory is
            // ACTUALLY mounted under is on the record.
            Step500("list-directories-entered,,terminal", 30_000, "@");

            // MEASURED 2026-07-31: ENTER-DIRECTORY IGNORES the name we supply - it mounted as
            // "210319H02-XX-01D" (the volume label) even when told "210319H02". So the directory
            // is named after the medium, while the domain's description file references
            // "(210319H02:FLOPPY-USER)".
            //
            // Does that still resolve? SINTRAN matches names by character PREFIX (the COMPS
            // matcher), and "210319H02" IS a prefix of "210319H02-XX-01D". If prefix matching
            // applies to the directory part of a file spec, the short reference is fine and the
            // segment opens are failing for an unrelated reason. One command settles it.
            Step500("list-files (210319H02:FLOPPY-USER)", 30_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            int atNd5 = ConsoleLength();
            Type("nd-500");
            int nd5 = RunUntilAny(atNd5, 60_000, "N500:", "ND-5000:");
            TestContext.Out.WriteLine($"----- @nd-500 ({(nd5 >= 0 ? "OK" : "STALL")}) -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atNd5)));
            if (nd5 < 0) { DumpConsole("nd500-swapfile-no-monitor"); Assert.Pass("captured: ND-500 monitor did not answer"); }

            // DEFINE-SWAP-FILE prompts for the file name.
            int atDef = ConsoleLength();
            Type("define-swap-file");
            RunUntilAny(atDef, 60_000, "name", "NAME", "N500:", "ND-5000:");
            Step500("swap-file-0", 120_000, "N500:", "ND-5000:");
            TestContext.Out.WriteLine("----- DEFINE-SWAP-FILE -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atDef)));

            // LIST-SWAP-FILE-INFO prompts for the swap file number.
            int atInfo = ConsoleLength();
            Type("list-swap-file-info");
            RunUntilAny(atInfo, 60_000, "number", "NUMBER", "N500:", "ND-5000:");
            Step500("0", 60_000, "N500:", "ND-5000:");
            TestContext.Out.WriteLine("----- LIST-SWAP-FILE-INFO -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atInfo)));

            // Now retry the thing that failed, in the SAME monitor session. If the swap file took
            // effect this gets past "Allocating memory" instead of SWAPPING SPACE NOT AVAILABLE.
            //
            // 300s, not 180s: the previous run reached "> Loading Swapper" and produced nothing
            // more inside 180s, and "no output yet" and "hung" are not the same claim. Give it
            // room before calling it a stall.
            // Same short directory name as ENTER-DIRECTORY above - the domain must be named the
            // way its own description file names it, or the segment references will not resolve.
            Step500("recover-domain (210319H02:FLOPPY-USER)LINKAGE-LOAD-H02",
                300_000, "Nll:", "N500:", "ND-5000:");

            // OUR side of whatever just happened. The monitor's own trap report cannot say which
            // capability table produced a zero - only that something was refused - and the run of
            // 2026-07-31 ended in "Protect violation / shadow process 5SWAP" reading segment 0
            // offset 4. LastProtectionViolation names CED, CAD and the operand addressing, which
            // is what separates "the domain genuinely has no such segment" from "we walked the
            // wrong table". Reuse the existing state line rather than re-deriving it here.
            if (_att != null && _att.Cpu != null)
                TestContext.Out.WriteLine(Nd5000StateLine("after-recover-domain"));

            // The swapper's actual conversation with SINTRAN: what it asked (MON number and
            // parameter addresses/values) and what SINTRAN wrote back on each restart. Measured
            // 2026-07-31: SEVEN 3MONCO restarts, all TAKEN, and the PC never moved off
            // 0x08008255 - so the swapper is re-issuing the SAME call from the SAME place and
            // this log is where an answer that does not satisfy it becomes visible.
            // MON 60B is the ONLY ND-100 -> ND-500 door, so this list IS the sequence of things
            // RECOVER-DOMAIN asked the ND-500 to do. Answers empirically what the static carve
            // cannot yet: the outer dispatch table binding command names to handlers is still an
            // open carve item, but the REQUESTS the command issues are observable right here.
            var sintran = _machine?.Dbg_Cpu?.sintran;
            if (sintran != null)
            {
                TestContext.Out.WriteLine($"----- MON 60B (N500M) calls ({sintran.Mon60Count}) -----");
                var m60 = sintran.Mon60Calls;
                for (int mi = 0; mi < m60.Count; mi++)
                    TestContext.Out.WriteLine("  " + m60[mi]);

                // Does the ND-100 System Monitor ever OPEN the domain segment? It has the whole
                // open/read/close set, and the floppy is never bulk-read during RECOVER-DOMAIN.
                TestContext.Out.WriteLine($"----- MON 50B (OpenFile) ({sintran.Mon50Count}) -----");
                var m50 = sintran.Mon50Opens;
                for (int mi = 0; mi < m50.Count; mi++)
                    TestContext.Out.WriteLine("  " + m50[mi]);
            }

            // Did the swap-file disk I/O actually reach the pack? The image is mounted from an
            // in-memory copy, so diffing the file can never answer this - the transfers have to
            // be observed as they happen.
            var smd = _machine?.FindDiscControllerSmd();
            if (smd != null)
            {
                // SWAP-FILE-0 sits at mass storage address 0o76110 = 31816 pages of 2048 bytes
                // (LIST-SWAP-FILE-INFO printed it), i.e. byte 65,159,168, and it is 5000 pages
                // long. Counting hits in that window across the WHOLE run answers the actual
                // question - the transfer log alone is bounded and cannot.
                const long SwapFileStart = 31816L * 2048L;
                const long SwapFileEnd = SwapFileStart + 5000L * 2048L;
                TestContext.Out.WriteLine(
                    $"----- SMD transfers ({smd.TransfersPerformed}) "
                    + $"swapFileHits={smd.CountTransfersInRange(SwapFileStart, SwapFileEnd)} "
                    + $"[{SwapFileStart}..{SwapFileEnd}) -----");
                // The swap-file transfers themselves, whenever they happened.
                var swapHits = smd.DescribeTransfersInRange(SwapFileStart, SwapFileEnd);
                TestContext.Out.WriteLine("----- SWAP FILE transfers -----");
                for (int si = 0; si < swapHits.Count; si++)
                    TestContext.Out.WriteLine("  " + swapHits[si]);

                // WHERE THE SWAP PAGE LANDED.
                //
                // The SMD log reports core=0x27C800, and an ND-100 DMA core address is a WORD
                // address: DMAWrite does WriteMemory16(coreAddress << 1, ...). So the page is at
                // ND-100 BYTE address 0x27C800 << 1 = 0x4F9000.
                //
                // A first attempt read BYTE 0x27C800 and got DEAD on every word - the wrong
                // place, not empty memory. That is exactly why the helper reports DEAD instead
                // of 0000: a bad address must not read as "the data is missing".
                //
                // 0x4F9000 is INSIDE the 5MPM window (0x420000 .. 0xC20000), at window offset
                // 0xD9000 - so the page should be visible to the ND-500 as its address 0xD9000.
                const uint SwapPageByte = 0x27C800u << 1;              // 0x4F9000
                TestContext.Out.WriteLine("----- swap page landing check -----");
                TestContext.Out.WriteLine($"  @0x{SwapPageByte:X6} (core word 0x27C800, byte): "
                    + DumpNd100Words(SwapPageByte, 8));
                TestContext.Out.WriteLine($"  window offset = 0x{SwapPageByte - MpmStart:X6} "
                    + $"(MpmStart=0x{MpmStart:X6}, inWindow={SwapPageByte >= MpmStart})");

                // DID THE DOMAIN FILES GET READ AT ALL? RECOVER-DOMAIN has to read
                // LINKAGE-LOAD-H02:PSEG/:DSEG off the floppy. The swapper ends up reading a
                // swap-file page that nothing ever wrote - so the question is whether the domain
                // content was ever fetched in the first place.
                var fd = _machine?.FindFloppyController();
                if (fd != null)
                {
                    TestContext.Out.WriteLine($"----- FLOPPY transfers ({fd.TransfersPerformed}) -----");
                    var ftl = fd.TransferLog;
                    int from = ftl.Count > 40 ? ftl.Count - 40 : 0;   // the tail is the interesting part
                    for (int fi = from; fi < ftl.Count; fi++)
                        TestContext.Out.WriteLine("  " + ftl[fi]);
                }
                else
                {
                    TestContext.Out.WriteLine("----- FLOPPY transfers: no controller found -----");
                }

                var tl = smd.TransferLog;
                for (int ti = 0; ti < tl.Count; ti++)
                    TestContext.Out.WriteLine("  " + tl[ti]);
            }

            // Every octobus block copy, with operands and the first word moved. The 31B
            // PhysicalWrite messages are how SINTRAN delivers the swapper's data, so this is
            // where "the answer arrived at the wrong address" would show.
            ReportCopyLog();

            var swapperMonLog = LiveMonCallLog;
            TestContext.Out.WriteLine($"----- swapper MON call log ({swapperMonLog?.Count ?? 0}) -----");
            if (swapperMonLog != null)
                for (int mi = 0; mi < swapperMonLog.Count; mi++)
                    TestContext.Out.WriteLine(swapperMonLog[mi]);

            // If the domain came up, finish the actual install: copy it onto (SYSTEM) and prove
            // the local copy exists. COPY-DOMAIN takes a QUOTED destination with no user prefix,
            // so it lands on the current user (SYSTEM).
            Step500("copy-domain (210319H02:FLOPPY-USER)LINKAGE-LOAD-H02,\"LINKAGE-LOAD-H02\"",
                300_000, "Nll:", "N500:", "ND-5000:");
            Step500("list-domain", 60_000, "Nll:", "N500:", "ND-5000:");
            Step500("exit", 30_000, "N500:", "ND-5000:", "@");
            Step500("exit", 30_000, "@");

            // THE VERIFICATION: list the files, do not trust a success message.
            Step500("list-files (SYSTEM)LINKAGE", 30_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            DumpConsole("nd500-swapfile");
            Assert.Pass("captured - see the transcript for whether the swap file was accepted and the domain loaded");
        }

        // ─────────────────────────────────────────────────────────────────────
        // THE DOCUMENTED NLL INSTALL - the installer PROGRAM, not RECOVER-DOMAIN.
        //
        // Everything before this drove RECOVER-DOMAIN, which
        // Installation/INSTALL-ND-LINKAGE-LOADER-AND-BACKUP-SYSTEM.md documents only as the
        // RECOVERY path for gotcha G12, and marks "pending live verification". The route ND
        // actually shipped is the installer on the floppy:
        //
        //     @(210319H02-XX-01D:FLOPPY-USER)IN-NLL-XX-H02:PROG
        //
        // presenting a 5-module menu that MUST be run in order 1..5:
        //     1 Get start information      (which users: defaults DOMAIN-USER and UTILITY)
        //     2 Delete product files       (strict YES/NO answers)
        //     3 Check environment and resources
        //     4 Copy product files         (only allowed after 3 says environment OK)
        //     5 Exit program
        //
        // WHY THIS MAY SUCCEED WHERE RECOVER-DOMAIN FAILS: module 4 does plain SINTRAN file
        // copies plus DEFINE-STANDARD-DOMAIN. Nothing there needs the ND-500 swapper running,
        // so it can sidestep the 5SWAP protect violation that stops RECOVER-DOMAIN dead.
        //
        // PREREQUISITES, all VERIFIED present on BIGDISK0-L.IMG with `ndtool -t` (2026-08-01):
        //   - Backup System I02: (UTILITY)BACKUP-SYS-I02:PROG, (UTILITY)BACKUP-SERV-I02:PROG,
        //     (SYSTEM)BACKUP-LOAD-I:MODE. Module 3 fails hard without it. There is NO
        //     210337I04-XX-01D floppy on this box - do not go hunting for one.
        //   - Users DOMAIN-USER and UTILITY both exist; only their quotas need raising.
        //
        // GOTCHAS ENCODED BELOW (all from the walkthrough's own observed session):
        //   G2 - a missing default user ABORTS the whole installer, so quotas go first.
        //   G4 - module 1 must be re-run every session, even just to CR through defaults.
        //   G6 - "(default: X)" prompts want a USER NAME, not Y/N. Bare CR accepts the
        //        default; answering "y" makes it look for a user literally named y and quit.
        //   G12 - module 4's domain copy can report success and copy NOTHING. Never trust
        //        "INSTALLATION FINISHED" - verify with @LIST-FILES (DOMAIN-USER).
        //
        // This is a CAPTURE, not a pass/fail gate. The installer's exact prompt wording is not
        // known ahead of time, so the loop below answers generically and the TRANSCRIPT is the
        // deliverable: it tells us the real prompts to script precisely next time.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void NllInstaller_RunFiveModules_Capture()
        {
            if (Environment.GetEnvironmentVariable("RETROCORE_NLL_FLOPPY") != "1")
                Assert.Ignore("Set RETROCORE_NLL_FLOPPY=1 to run the NLL installer capture.");

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "ESC -> ENTER");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");   // no password on this image
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty password -> @");

            // SET-AVAILABLE before anything ND-500 touches the machine. Every ND-500 result from
            // this harness taken without it is suspect - see the memory note on ordering.
            Step500("set-avail", 60_000, "@");

            // G2/G5: quotas BEFORE the installer starts, because a shortfall aborts it outright
            // rather than letting us retry. GIVE-USER-SPACE ADDS, it does not set.
            Step500("give-user-space domain-user 1000", 60_000, "@");
            Step500("give-user-space utility 500", 60_000, "@");

            // THE ND-500 SWAP FILE. Measured 2026-08-01: without it the finished, correctly
            // installed domain still refuses to start -
            //     ND-5000: linkage-loader
            //     > Loading Control Store / > Loading Swapper
            //     > Allocating memory - 7110B pages
            //     SWAPPING SPACE NOT AVAILABLE
            // This pack ships with NO ND-500 swap file, and the harness refreshes the pack every
            // run, so it has to be recreated in-session. Per ND-30.003.007 section 3.3.9 the file
            // must be CONTIGUOUS, which is what a non-zero answer to "NUMBER OF PAGES:" produces.
            // SYSTEM needs the space first - GIVE-USER-SPACE ADDS, it does not set.
            Step500("give-user-space system 8000", 60_000, "@");
            int atSwapCf = ConsoleLength();
            Type("create-file swap-file-0:swap");
            RunUntilAny(atSwapCf, 30_000, "PAGES", "@");
            Step500("5000", 120_000, "@");
            Step500("list-files (SYSTEM)SWAP-FILE", 30_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            // Mount the distribution floppy. Prefix matching is PROVEN to work on this pack
            // (2026-08-01: "@list-files (210319H02:FLOPPY-USER)" listed all 8 files even though
            // the directory mounts under the volume label), so the short form is safe here.
            Step500("enter-dir,,f-d-1,0", 60_000, "@");
            Step500("list-directories-entered,,terminal", 30_000, "@");
            Step500("list-files (210319H02:FLOPPY-USER)", 30_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            // Start the installer. It copies itself to SYSTEM, disables Escape, and enables
            // termination handling before showing the menu, so this first step is slow.
            int atRun = ConsoleLength();
            Type("(210319H02:FLOPPY-USER)IN-NLL-XX-H02:PROG");
            RunUntilAny(atRun, 180_000, ":", "?", "@");
            TestContext.Out.WriteLine("----- installer start -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atRun)));

            // Drive the whole installer with BARE CARRIAGE RETURNS. Nothing else.
            //
            // MEASURED 2026-08-01: the menu prompt auto-advances its own default -
            // ">>Which module do you want to execute? (default:'1')", then '2', then '3' - so
            // simply accepting the default every time walks modules 1..5 in the required order.
            // Every intervening question is likewise a "(default:'X')" prompt that CR accepts
            // (G6: these want a VALUE, and CR supplies the default).
            //
            // The earlier shape typed the module NUMBERS explicitly and desynced: it sent "3"
            // while the installer was asking ">>On which user do you want to place the domain?",
            // which came back as "User 3 does not exist!". It recovered, but a driver that can
            // inject a stray digit into a user-name prompt is one that can silently install the
            // product in the wrong place. Bare CR cannot.
            //
            // Budget: 400 CRs is far more than the run needs (the measured 1..3 walk took about
            // 30 prompts) and exists only so a prompt loop cannot spin forever (G3 saw the exit
            // question repeat three times). Per-prompt timeout is generous because module 4
            // copies 105 pages of segment files off the floppy.
            bool sawCopyFinished = false;
            for (int step = 0; step < 400; step++)
            {
                int atStep = ConsoleLength();
                Type("");
                int hit = RunUntilAny(atStep, 300_000, ":", "?", "@");
                if (hit < 0)
                {
                    TestContext.Out.WriteLine($"----- STALL after {step} CRs -----");
                    break;
                }

                string slice = ConsoleText().Substring(System.Math.Max(0, atStep));
                TestContext.Out.WriteLine($"[cr {step}] {slice}");

                if (slice.Contains("COPYING FINISHED") || slice.Contains("INSTALLATION FINISHED"))
                    sawCopyFinished = true;

                // STOP ONLY once the copy has actually been reported AND we are back at a bare
                // SINTRAN prompt.
                //
                // Do NOT stop on "@" alone. That was the previous bug: the installer ECHOES its
                // own SINTRAN commands - "@disable-escape-func", "@define-term-handl",
                // "@enable-term-handl" - during start-up, so an "@" test fired after about three
                // carriage returns and abandoned the run before the menu had even appeared. The
                // transcript still filled in afterwards (the machine keeps running through the
                // later steps), which made the abandoned run LOOK like a stalled installer rather
                // than a driver that had walked away. Requiring sawCopyFinished first makes an
                // early "@" harmless.
                if (sawCopyFinished && slice.TrimEnd().EndsWith("@"))
                    break;
            }
            TestContext.Out.WriteLine($"----- installer finished, sawCopyFinished={sawCopyFinished} -----");

            // Whatever the installer claimed, THIS is the verification (G12): the domain files
            // must actually exist on DOMAIN-USER. An empty listing means module 4 copied nothing,
            // no matter what it printed.
            Step500("list-files (domain-user)", 60_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");
            Step500("list-files (utility)linkage", 60_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            // ─── G12 RECOVERY, WITHOUT THE ND-500 ───────────────────────────
            //
            // MEASURED 2026-08-01: the installer printed INSTALLATION - FINISHED, and
            //   "Copying the file: LINKAGE-LOAD-H02:UTIL to user UTILITY"      WORKED
            //   "Copying the domain: LINKAGE-LOAD-H02 to user DOMAIN-USER"     copied NOTHING
            // @LIST-FILES (DOMAIN-USER) came back EMPTY while (UTILITY)LINKAGE-LOAD-H02:UTIL
            // was there. That is gotcha G12 reproduced exactly: plain file copies work, the
            // DOMAIN copy reports success and does nothing. The standard domain LINKAGE-LOADER
            // now points at a user with no files.
            //
            // The walkthrough's recovery is RECOVER-DOMAIN from the floppy - but that starts the
            // ND-500 swapper, which on this pack dies with a 5SWAP protect violation. So try the
            // route that needs no ND-500 at all.
            //
            // WHY THIS SHOULD WORK: the floppy is a COMPLETE NLL installation under FLOPPY-USER -
            // DESCRIPTION-FILE:DESC plus LINKAGE-LOAD-H02:PSEG/:DSEG/:LINK. Copying those four
            // files onto a user gives that user a populated description file naming a domain
            // whose segment files sit right beside it. Nothing in that is ND-500 work; it is four
            // ordinary SINTRAN file copies.
            //
            // Target is SYSTEM, not DOMAIN-USER, deliberately: per ND-60.136.04A section 8.1.2
            // the RECOVER-DOMAIN search order finds domains on SYSTEM automatically for every
            // user, so no standard domain or friend relationship is needed to reach it.
            //
            // ASSUMPTION, stated because it is the thing most likely to be wrong: that the
            // floppy's description file refers to its segments in a way that still resolves once
            // the files live on a different user. If it hard-codes "(210319H02:FLOPPY-USER)",
            // the copy will not be enough and the transcript will say so - which is exactly what
            // this step is here to find out. COPY-DOMAIN exists to rewrite such references, and
            // COPY-FILE does not.
            // RE-ENTER THE FLOPPY FIRST. Measured 2026-08-01: all four copies answered
            // "DIRECTORY NOT ENTERED". Module 4 finishes with "Remove floppy 210319H--01D from
            // station 1 unit 0", and the installer releases the directory as part of that - so by
            // the time these copies run there is no floppy directory to read from. The image is
            // still attached to the emulated drive, so simply entering it again is enough.
            Step500("enter-dir,,f-d-1,0", 60_000, "@");
            Step500("list-directories-entered,,terminal", 30_000, "@");

            // KEEP EACH COMMAND SHORT. Measured 2026-08-01: the fully-spelled form
            //     copy-file "(SYSTEM)LINKAGE-LOAD-H02:PSEG","(210319H02:FLOPPY-USER)LINKAGE-LOAD-H02:PSEG"
            // came back "TOO LONG STRING" - SINTRAN's command buffer cut the line at roughly 72
            // characters, and the truncated tail then ran together with the NEXT command in the
            // transcript. Two shortenings fix it, both ordinary SINTRAN:
            //   - drop the destination user entirely; we are logged in as SYSTEM, so an unprefixed
            //     name lands on SYSTEM anyway.
            //   - abbreviate the source directory to "(21:fl)". Per gotcha G8 that prefix form
            //     works while exactly ONE floppy directory is entered, which is the case here.
            // Destination names stay QUOTED - that is what makes SINTRAN create a file that does
            // not exist yet.
            // MEASURED 2026-08-01, AND NOT YET EXPLAINED: with the directory demonstrably entered
            // (LIST-DIRECTORIES-ENTERED shows it), all four copies answered "NOT DIRECTORY
            // ACCESS" - even though EARLIER IN THE SAME RUN, before the installer, LIST-FILES on
            // the same floppy worked. Something about the installer's own
            // enter/remove-floppy/release cycle leaves the re-entered directory without read
            // access, and I do not know what.
            //
            // So probe instead of guessing. These two listings say whether the directory is
            // READABLE at this point and whether the failure depends on how the name is
            // abbreviated - "(21:fl)" is what failed, "(210319H02:FL)" is the longer form that is
            // still short enough to clear the ~72-character command buffer. If both listings
            // work, the problem belongs to COPY-FILE rather than to directory access; if both
            // fail, the directory really is not readable and the re-entry is what needs fixing.
            Step500("list-files (21:fl)", 60_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");
            Step500("list-files (210319H02:FLOPPY-USER)", 60_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            // QUOTE THE DESTINATION ONLY - NEVER THE SOURCE.
            //
            // MEASURED 2026-08-01: quoting BOTH specs gave "NOT DIRECTORY ACCESS" on all four
            // copies, while the probes immediately above listed the very same floppy files
            // without trouble. So the directory is readable and the refusal belongs to COPY-FILE.
            //
            // EXPLANATION (best supported by the evidence, not certain): in SINTRAN a QUOTED file
            // name means "create this file". Quoting the SOURCE therefore asked SINTRAN to create
            // a file on the floppy - a write to a medium that cannot take one - and SINTRAN
            // echoed exactly that second parameter back before refusing. Leaving the source
            // unquoted makes it an ordinary open-for-read, which the listings prove works.
            //
            // The destination stays quoted, because those four files genuinely do not exist on
            // SYSTEM yet and creation is what we want there.
            Step500("cop-fil \"DESCRIPTION-FILE:DESC\",(210319H02:FL)DESCRIPTION-FILE:DESC", 120_000, "@");
            Step500("cop-fil \"LINKAGE-LOAD-H02:PSEG\",(210319H02:FL)LINKAGE-LOAD-H02:PSEG", 300_000, "@");
            Step500("cop-fil \"LINKAGE-LOAD-H02:DSEG\",(210319H02:FL)LINKAGE-LOAD-H02:DSEG", 300_000, "@");
            Step500("cop-fil \"LINKAGE-LOAD-H02:LINK\",(210319H02:FL)LINKAGE-LOAD-H02:LINK", 120_000, "@");

            // Prove the copies landed before asking the monitor to use them.
            Step500("list-files (SYSTEM)LINKAGE", 60_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");
            Step500("list-files (SYSTEM)DESCRIPTION", 60_000, "OUTPUT FILE", "@");
            Step500("", 30_000, "@");

            // THE ACTUAL TEST OF THE INSTALL: can the monitor now list and start the domain?
            // LIST-DOMAIN reads the description file only - if that answers with the domain
            // name, the copy carried real content and the description file parses on its new
            // user. Starting it is the stronger proof but needs the swapper, so a stall here is
            // expected on this pack and is NOT evidence against the copy.
            int atNd = ConsoleLength();
            Type("nd-500");
            RunUntilAny(atNd, 120_000, "N500:", "ND-5000:", "@");
            TestContext.Out.WriteLine("----- @nd-500 after manual copy -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atNd)));

            // Tell the monitor about the swap file created above, in this SAME monitor session -
            // re-entering @ND-500 would redo the whole control-store and swapper bring-up.
            Step500("define-swap-file", 120_000, "File name", "N500:", "ND-5000:");
            Step500("swap-file-0", 120_000, "N500:", "ND-5000:");
            Step500("list-swap-file-info", 60_000, "Swap file number", "N500:", "ND-5000:");
            Step500("0", 60_000, "N500:", "ND-5000:");

            Step500("list-domain", 120_000, "N500:", "ND-5000:", "Nll:", "@");
            Step500("", 60_000, "N500:", "ND-5000:", "Nll:", "@");

            // MEASURED 2026-08-01 - THIS WORKS. The four copies above are enough:
            //     Domain no.   0: SCRATCH-DOMAIN
            //     Domain no.   1: LINKAGE-LOAD-H02.......................SA:   26000006721
            // The monitor reads the copied description file on its NEW user and reports the
            // domain WITH a start address, so the floppy's description file does not hard-code
            // its own directory the way the earlier note feared. COPY-DOMAIN is not needed.
            //
            // Name it as the standard domain, which is what makes "LINKAGE-LOADER" resolve the
            // way the manual and the installer both expect. The domain lives on SYSTEM here, so
            // no owner prefix is required.
            Step500("define-standard-domain linkage-loader linkage-load-h02", 120_000,
                "N500:", "ND-5000:", "Nll:", "@");
            Step500("list-domain", 120_000, "N500:", "ND-5000:", "Nll:", "@");
            Step500("", 60_000, "N500:", "ND-5000:", "Nll:", "@");

            // THE LAST STEP, AND THE ONE MOST LIKELY TO STALL: actually START the loader.
            // Unlike everything above, this DOES need the ND-500 swapper, which on this pack
            // dies with a 5SWAP protect violation. So a stall or a trap here says nothing about
            // whether the install is correct - the install is already proven by LIST-DOMAIN.
            // It is here to record exactly how far the domain gets once it is asked to run.
            Step500("linkage-loader", 300_000, "Nll:", "N500:", "ND-5000:", "@");
            Step500("exit", 60_000, "N500:", "ND-5000:", "@");

            DumpConsole("nll-installer");
            Assert.Pass("captured - read the transcript for the installer's real prompts and whether DOMAIN-USER received the domain");
        }

        /// <summary>
        /// Type one command and wait for any of the given prompts, echoing the console slice.
        /// Unlike RunNd500Command this takes the expected prompts explicitly, because the NLL
        /// install walks through THREE different prompts (@, N500:, NLL:).
        /// </summary>
        /// <summary>
        /// Find the page table / level through which SINTRAN's RESIDENT symbols are readable.
        /// </summary>
        /// <remarks>
        /// Resident symbol addresses (SYMBOL-1-LIST / SYMBOL-2-LIST) describe the PIT-MAPPED
        /// resident image, NOT physical memory - a raw physical read of them returns zeros that
        /// look exactly like "this variable is zero", which has already produced several wrong
        /// root causes. So sweep the page tables and accept ONLY a mapping that reproduces a
        /// known anchor.
        ///
        /// ANCHOR: MNCTAB (0o11773) is an INTEGER ARRAY whose elements are literally the NNCnn
        /// patch-site addresses (DP-P2-VARIABLES.NPL:211), every one an independently known
        /// symbol. Six consecutive matches cannot be coincidence.
        ///
        /// CAVEAT: necessary but NOT sufficient. MNCTAB's page is shared across levels while
        /// other pages are not, so a match here does not guarantee an unrelated address reads
        /// correctly on the same mapping - anchor again near what you actually care about.
        /// </remarks>
        private static bool TryFindResidentMapping(RetroCore.CPU.ND100.CpuND100 nd100, out int pil, out bool useApt)
        {
            ushort[] expect = { 0x258E, 0x25A7, 0x25B7, 0x25E7, 0xB636, 0xB829 }; // NNC01..NNC06
            for (int p = 15; p >= 0; p--)
            {
                for (int apt = 0; apt < 2; apt++)
                {
                    bool all = true;
                    for (int i = 0; i < expect.Length; i++)
                    {
                        ushort? got = nd100.Dbg_ReadVirtualWord(0x13FBu + (uint)i, apt != 0, p);
                        if (got == null || got.Value != expect[i]) { all = false; break; }
                    }
                    if (all) { pil = p; useApt = apt != 0; return true; }
                }
            }
            pil = -1; useApt = false; return false;
        }

        /// <summary>
        /// 5MBBANK PROBE (2026-07-29). The swapper receives its message pointer as
        /// CNVWADR(A=5MBBANK, D=message offset) - see 5ACTSWAPPER, MP-P2-N500.NPL:144766 -
        /// and we measure it arriving in the swapper's HSWPI as the raw 0x00008E30 with no
        /// bank component at all. Either 5MBBANK is zero (SINTRAN-side defect, and then the
        /// question is who failed to run XMSINIT) or it is right and 0x8E30 IS the correct
        /// stored form, which moves the whole defect onto how our RIOM maps it.
        ///
        /// 5MBBANK is a RESIDENT cell (004654B = 0x9AC as an ND-100 WORD address;
        /// ND500-HANDLERS-OVERLAY.md line 66 and OCTOBUS-DRIVER-ROUTINES-CARVE.md line 132
        /// both pin it there), so it must be read THROUGH THE MMU. A raw physical read
        /// returns 0 and would fake the very defect we are hunting.
        ///
        /// XMSINIT (RP-P2-N500.NPL:131133) computes it as
        ///     5FPMAILBOX =: D:=0 ; AD SH 12 ; A =: 5MBBANK
        /// i.e. the HIGH word of (5FPMAILBOX shifted left 12). Printing the live cell AND
        /// that recomputation side by side tells a zero apart from a wrong shift.
        ///
        /// Call this DURING the run (the resident mapping anchor is not reliably findable
        /// once the flow has finished), not only from the end-of-test dump.
        /// </summary>
        /// <summary>
        /// Raw physical ND-100 words at a BYTE address, for comparing two candidate landing
        /// places for the same data. 0xDEAD marks a read that threw, so an unreadable address
        /// cannot be mistaken for a zero one - the whole point here is telling those apart.
        /// </summary>
        private string DumpNd100Words(uint byteAddr, int count)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < count; i++)
            {
                ushort w;
                try { w = _machine.mem.ReadMemory32W(byteAddr + (uint)(i * 2), false); }
                catch { w = 0xDEAD; }
                if (i > 0) sb.Append(' ');
                sb.Append(w.ToString("X4"));
            }
            return sb.ToString();
        }

        /// <summary>
        /// Print the ND-100 cell that bounds SINTRAN's physical-segment free list.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this one cell</b></para>
        /// Carved 2026-09-07 from <c>030-S3SM5.dis</c> and the L07 symbol table. The chain that
        /// ends in the message NO FREE PHYSICAL SEGMENT is three routines long and every step is
        /// read from bytes:
        ///  - <c>INPHS</c> at <c>147532B</c> BUILDS the free list. Its loop reads its bound at
        ///    <c>147542B</c> as <c>LDT I 111</c> - indirect through the pool word at <c>147653B</c>,
        ///    which holds <c>000051</c> - so the bound is the cell at word address <c>51B</c>. The
        ///    symbol table's <c>5NPHS=000051</c> is that address.
        ///  - <c>GPHSE</c> at <c>067153B</c> WALKS the list, taking the first element whose
        ///    <c>entry[1]</c> is 0 and following <c>entry[0]</c> as the link.
        ///  - Running off the end loads the pool word at <c>067224B</c>, which holds <c>001052</c>
        ///    = <c>NOPHSEG</c> (<c>5P-P2-MON60.NPL:120</c>), and takes the error exit.
        /// So the list holds exactly <c>M[51B]</c> elements and a zero there means the allocator
        /// can never succeed. This prints that number directly, as a cross-check on what
        /// LIST-SYSTEM-PARAMETERS reports for NO-OF-PHYSICAL-SEGMENTS.
        /// <para><b>The address convention, because it cost a wrong conclusion</b></para>
        /// A P-relative displacement in this listing is <c>P + disp</c>, NOT <c>P + 1 + disp</c>.
        /// The disassembler resolves its own jump targets and every one of them proves it
        /// (<c>067142 JMP I 10 -> 067152</c>). Reading it the other way lands on a NEIGHBOURING
        /// pool word, which is another plausible constant, so the mistake reads as a finding.
        /// <para><b>Not asserted</b></para>
        /// That <c>M[51B]</c> is the same storage LIST-SYSTEM-PARAMETERS prints. They are expected
        /// to agree and disagreeing would itself be the finding, which is why both are captured.
        /// </remarks>
        /// <param name="tag">
        /// Where in the ladder this reading was taken, printed with the value.
        /// </param>
        private void DumpPhysSegFreeListBound(string tag)
        {
            var nd100 = _machine?.Dbg_Cpu;
            if (nd100 == null)
            {
                TestContext.Out.WriteLine($"----- PHYS-SEG FREE-LIST BOUND ({tag}): no ND-100 CPU -----");
                return;
            }
            if (!TryFindResidentMapping(nd100, out int pil, out bool apt))
            {
                TestContext.Out.WriteLine(
                    $"----- PHYS-SEG FREE-LIST BOUND ({tag}): no resident mapping, cannot read 51B -----");
                return;
            }
            ushort? bound = nd100.Dbg_ReadVirtualWord(0x29, apt, pil);   // 0o51 = 41 = 0x29
            // MEASURED run609, BOTH readings: 0o42225 (17557), identical before start-swapper and
            // after the failing place-domain. The monitor's own LIST-SYSTEM-PARAMETERS printed
            // NO-OF-PHYSICAL-SEGMENTS = 740B in the same run. 0o42225 is not 0o740, so THIS CELL IS
            // NOT THE PHYSICAL-SEGMENT COUNT and the `5NPHS = the free-list bound` reading that
            // this probe was built on is NOT supported. Left in place and reworded rather than
            // deleted: the value is stable across the failure, which is itself worth knowing, and
            // a probe quietly removed leaves no record that its premise was tested and failed.
            TestContext.Out.WriteLine(
                $"----- ND-100 WORD 0o51 ({tag}) = "
                + (bound.HasValue ? $"0o{Convert.ToString(bound.Value, 8)} ({bound.Value})" : "(unreadable)")
                + " | candidate for INPHS 147542B's free-list bound - REFUTED in run609: the monitor"
                + " printed NO-OF-PHYSICAL-SEGMENTS=740B and this cell reads 0o42225. Not the count. -----");
        }

        /// <summary>
        /// Dumps one 25-field process context block by reading it THROUGH THE MPM WINDOW, so it
        /// works on both rounds (the CpuND500 <c>DumpContextBlock</c> exists only on the macro
        /// round). Field order and offsets follow ND-05.017.01 Appendix A.1, the same list
        /// <c>CpuND500.DumpContextBlock</c> prints. On the microword round it also prints the live
        /// CpuND5000UC P/L/B/R and the microword Mpc, so "what the block holds" and "what the CPU is
        /// running with" sit next to each other.
        /// </summary>
        /// <param name="tag">Where in the ladder this was sampled.</param>
        /// <param name="ctxNd500">ND-500 physical byte address of the block (area base + 0x100*(X5CPU+1)).</param>
        private void DumpContextBlockViaWindow(string tag, uint ctxNd500)
        {
            var st = St;
            if (st == null)
            {
                TestContext.Out.WriteLine($"----- context block via window ({tag}): no station -----");
                return;
            }
            if (ctxNd500 < 0x100)
            {
                TestContext.Out.WriteLine(
                    $"----- context block via window ({tag}): CTXBASE unknown (0x{ctxNd500:X8}) - "
                    + "the OFFSET(0o20) cell was not read on this round, so there is no block address -----");
                return;
            }
            uint nd100 = ((IServicerHost)st).Nd500AddressBase + ctxNd500;
            string[] names =
            {
                "P", "L", "B", "R", "I1", "I2", "I3", "I4", "A1", "A2", "A3", "A4",
                "E1", "E2", "E3", "E4", "ST1", "ST2", "PS", "TOS", "LL", "HL", "THA", "CED", "CAD",
            };
            var sb = new StringBuilder();
            sb.Append($"----- context block via window ({tag}) nd500=0x{ctxNd500:X8} nd100=0x{nd100:X8} -----\n");
            int nonZero = 0;
            for (int i = 0; i < names.Length; i++)
            {
                uint a = nd100 + (uint)(i * 4);
                uint v;
                try
                {
                    v = ((uint)st.ReadNd100Word(a) << 16) | st.ReadNd100Word(a + 2);
                }
                catch (Exception ex)
                {
                    sb.Append($"  +0x{i * 4:X2} {names[i],-4} (read failed: {ex.Message})\n");
                    continue;
                }
                if (v != 0) nonZero++;
                sb.Append($"  +0x{i * 4:X2} {names[i],-4} = 0x{v:X8}\n");
            }
            sb.Append($"  -> {nonZero} of {names.Length} fields non-zero\n");
            // Flush the uncapped MON trail at this snapshot so the boot-time exchange is on disk
            // even if the run dies later. Safe when the trail was never opened.
            _att?.Bridge?.FlushMonLog();
            // SWAPPER DESCRIPTOR-LOOP CELLS (2026-09-08), both rounds. The loop at ND-500
            // 0o72520-72640 runs `b.254 := 1; h1 := r.2 (r=b.320); h1 =: b.360;` then
            // `... w incr b.34; w incr b.254; h4 := b.360; w comp2 b.254,r4; if <<= go back`.
            // On the microword round b.34/b.254 were measured at 0x436/0x437 (1078/1079
            // iterations). Read the bound and counters through the window on BOTH rounds so
            // "count differs" (message/RIOM) is told apart from "same count, loop runs on"
            // (halfword-extend or unsigned-compare divergence in CpuND5000UC).
            // [ASSUMPTION, from the observed pairs b.34->phys 0x4DB7C and b.254->phys 0x4DC0C
            //  with B=0x08024360: swapper D-space virtual 0x08024360 maps to ND-500 phys 0x4DB60,
            //  i.e. phys = virt - 0x08024360 + 0x4DB60. Every cell below uses that.]
            try
            {
                uint wb = ((IServicerHost)st).Nd500AddressBase;
                uint pB = 0x4DB60u;                 // phys of B (0x08024360)
                uint b34 = pB + 0x1Cu;              // b.34  (0o34 = 28)
                uint b254 = pB + 0xACu;             // b.254 (0o254 = 172)
                uint b320 = pB + 0xD0u;             // b.320 (0o320 = 208) - pointer r
                uint b360 = pB + 0xF0u;             // b.360 (0o360 = 240) - the loop bound (halfword)
                uint R32(uint a) => ((uint)st.ReadNd100Word(wb + a) << 16) | st.ReadNd100Word(wb + a + 2);
                ushort R16(uint a) => st.ReadNd100Word(wb + a);
                uint rPtr = R32(b320);
                sb.Append($"  ----- swapper descriptor-loop cells ({tag}) [phys=virt-0x08024360+0x4DB60 assumed] -----\n");
                sb.Append($"  b.34  @phys 0x{b34:X6}  = 0x{R32(b34):X8}   (loop index)\n");
                sb.Append($"  b.254 @phys 0x{b254:X6} = 0x{R32(b254):X8}   (loop counter, compared with r4)\n");
                sb.Append($"  b.360 @phys 0x{b360:X6} = 0x{R16(b360):X4}       (loop BOUND halfword, from h1 := r.2)\n");
                sb.Append($"  b.320 @phys 0x{b320:X6} = 0x{rPtr:X8}   (r = record pointer; r.2 is the page count)\n");
                if (rPtr >= 0x08024000u && rPtr < 0x08028000u)
                {
                    uint rPhys = rPtr - 0x08024360u + 0x4DB60u;
                    sb.Append($"    r.0..r.7 @phys 0x{rPhys:X6}: {R16(rPhys):X4} {R16(rPhys + 2):X4} {R16(rPhys + 4):X4} {R16(rPhys + 6):X4}  -> r.2 (page count) = 0x{R16(rPhys + 2):X4}\n");
                }
                else
                {
                    sb.Append("    (r pointer is outside the swapper D-space window this mapping covers - not decoded)\n");
                }
            }
            catch (Exception ex)
            {
                sb.Append($"  (descriptor-loop cell read failed: {ex.Message})\n");
            }
            // RIOM INTAKE vs SOURCE (2026-09-08), both rounds. The swapper's main loop copies the
            // SWMSG in with `h riom [0x240B4],0x240BC,[count]` - source = the SWPINFO cell (window
            // byte 0x8E30 on this lane), dest = D-space 0x080240BC, count per fn (fn 3 = 138 hw).
            // The page-pair table the descriptor loop walks (`by2 laddr b.70+` with b.50*4) sits
            // in the same D-space. Print source, intake and pair table side by side so "RIOM copied
            // the wrong bytes" and "SINTRAN sent count=0xFFF" are told apart by looking.
            try
            {
                uint wb = ((IServicerHost)st).Nd500AddressBase;
                ushort R16(uint a) => st.ReadNd100Word(wb + a);
                var src = new StringBuilder();
                for (uint i = 0; i < 24; i++) src.Append($"{R16(0x8E30u + i * 2):X4} ");
                sb.Append($"  ----- RIOM source SWMSG @window byte 0x8E30, hw 0..23 ({tag}) -----\n    {src}\n");
                uint intake = 0x4DB60u - (0x08024360u - 0x080240BCu);   // = phys 0x4D8BC (buffer sits 0x2A4 below B) [same mapping assumption]
                var ib = new StringBuilder();
                for (uint i = 0; i < 24; i++) ib.Append($"{R16(intake + i * 2):X4} ");
                sb.Append($"  ----- RIOM intake buffer D-space 0x080240BC (phys 0x{intake:X6}), hw 0..23 -----\n    {ib}\n");
                uint pairs = 0x4DB60u + 0x38u;                          // b.70 (0o70 = 56)
                var pb = new StringBuilder();
                for (uint i = 0; i < 8; i++) pb.Append($"{{{R16(pairs + i * 4):X4},{R16(pairs + i * 4 + 2):X4}}} ");
                sb.Append($"  ----- page-pair table at b.70 (phys 0x{pairs:X6}), 8 x {{start,count}} -----\n    {pb}\n");
                if (_hwAtt?.Cpu != null && _hwAtt.Cpu.DataResolveLog.Count > 0)
                {
                    sb.Append($"  ----- RIOM data-address resolutions (P in 0x080082E0..0x08008300): {_hwAtt.Cpu.DataResolveLog.Count} -----\n");
                    int max = Math.Min(Environment.GetEnvironmentVariable("RETROCORE_ND5000_RESOLVELOG") != null ? _hwAtt.Cpu.DataResolveLogCap : 24, _hwAtt.Cpu.DataResolveLog.Count);
                    for (int i = 0; i < max; i++) sb.Append("    ").Append(_hwAtt.Cpu.DataResolveLog[i]).Append('\n');
                }
            }
            catch (Exception ex)
            {
                sb.Append($"  (RIOM intake/source read failed: {ex.Message})\n");
            }
            if (_hwAtt?.Cpu != null)
            {
                var r = _hwAtt.Cpu.Regs;
                sb.Append($"  microword CPU now: P=0x{r.P:X8} L=0x{r.L:X8} B=0x{r.B:X8} R=0x{r.R:X8}"
                          + $" Mpc=0o{Convert.ToString(_hwAtt.Cpu.State.Mpc, 8)} stopped={_hwAtt.Cpu.State.Stopped}\n");
                lock (_uwValueWatch)
                {
                    sb.Append($"  ----- microword writes of value 0x437 so far: {_uwValueWatch.Count} -----\n");
                    for (int i = 0; i < _uwValueWatch.Count; i++) sb.Append(_uwValueWatch[i]).Append('\n');
                }
                lock (_uwPcWatch)
                {
                    sb.Append($"  ----- swapper EILPHSNO ($2067) reject sites reached: {_uwPcWatch.Count} -----\n");
                    for (int i = 0; i < _uwPcWatch.Count; i++) sb.Append(_uwPcWatch[i]).Append('\n');
                }
                if (_hwAtt?.Adapter != null)
                {
                    var ad = _hwAtt.Adapter;
                    sb.Append($"  ----- P-watch mechanism: G,OOPS boundaries seen={ad.MacroPcBoundariesSeen}"
                              + $" range[0x{ad.MacroPcRangeLo:X8}..0x{ad.MacroPcRangeHi:X8}) hits={ad.MacroPcRangeHits} (SAMPLED at tick ends only) -----\n");
                }
                if (_uwTrace != null)
                {
                    long lines = _uwTrace.Lines;
                    _hwAtt.Cpu.StateTrace = null;
                    _uwTrace.Flush();
                    _uwTrace.Dispose();
                    _uwTrace = null;
                    _uwTraceDone = true;
                    sb.Append($"  ----- microword descriptor-region state trace: {lines} lines written to "
                              + System.IO.Path.Combine(Environment.GetEnvironmentVariable("TEMP") ?? ".", "run-uwtrace-descriptor.log")
                              + " -----\n");
                }
            }
            TestContext.Out.Write(sb.ToString());
        }

        /// <summary>
        /// ND-500 byte address of the context block whose stand-in read (at the parked Mpc 0o647)
        /// arms the microword state trace. RETROCORE_ND5000_UWTRACE_CTX (hex), default 0x2A100 =
        /// process 0 (the swapper); 0x2A200 = process 1 (the user program started by `run`).
        /// </summary>
        private static readonly uint UwTraceCtx = ParseHexEnv("RETROCORE_ND5000_UWTRACE_CTX", 0x2A100u);

        /// <summary>
        /// Alternative trace arm (2026-09-09, rung 12): RETROCORE_ND5000_UWTRACE_FN=&lt;hex fn&gt; arms the
        /// microword state trace when the swapper's FN cell (D-space 0x080240B0 = phys 0x4D8B0) is
        /// WRITTEN with that function code - i.e. at MSG_CONMC's write-back of SINTRAN's 3MONCO that
        /// hands the swapper the job - so the trace covers that job's execution (fn 0x18 = the
        /// segment-declare that must fill descriptor entry +0o14, run677/678). 0xFFFFFFFF = off.
        /// The context-block arm above stays in force; whichever fires first wins.
        /// </summary>
        private static readonly uint UwTraceFn = ParseHexEnv("RETROCORE_ND5000_UWTRACE_FN", 0xFFFFFFFFu);

        /// <summary>
        /// Which write of the RETROCORE_ND5000_UWTRACE_FN value arms the trace (1 = the first). Decimal,
        /// RETROCORE_ND5000_UWTRACE_FN_NTH. SINTRAN hands the swapper the same fn code several times
        /// (run680/681: 0x18 three times, once per declared segment), so the value alone does not pick
        /// the job.
        /// </summary>
        private static readonly int UwTraceFnNth = (int)ParseHexEnv("RETROCORE_ND5000_UWTRACE_FN_NTH", 1u, decimalNotHex: true);
        private int _uwTraceFnSeen;

        /// <summary>Descriptor-table dumps still allowed in the microword value watch (rung 12).</summary>
        private int _uwDescriptorDumpsLeft = 12;

        /// <summary>
        /// Row cap of the microword value watch (the N5STA/SWPST/FN/DISP/0x437 rows and the
        /// 3MONCO@ answer-field rows). RETROCORE_ND5000_UWVALUE_CAP, decimal, default 1500 - the
        /// old literal. The rows are first-N, and place-domain alone fills 1500 of them, so a
        /// question about the `run` step (B31 cause 3: which swapper function answered 2067B for
        /// CPU-STAT's GSWSP) needs a bigger cap, not a different watch.
        /// </summary>
        private static readonly int UwValueWatchCap = (int)ParseHexEnv("RETROCORE_ND5000_UWVALUE_CAP", 1500u, decimalNotHex: true);

        /// <summary>Microword state-trace line cap. RETROCORE_ND5000_UWTRACE_LINES, default 20000.</summary>
        private static readonly int UwTraceLines = (int)ParseHexEnv("RETROCORE_ND5000_UWTRACE_LINES", 20000u, decimalNotHex: true);

        private static uint ParseHexEnv(string name, uint fallback, bool decimalNotHex = false)
        {
            string? text = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            text = text.Trim();
            if (!decimalNotHex && text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text.Substring(2);
            return decimalNotHex
                ? (uint.TryParse(text, out uint d) ? d : fallback)
                : (uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out uint h) ? h : fallback);
        }

        /// <summary>Rows from the value-triggered microword write watch (see the hw-round attach).</summary>
        private readonly List<string> _uwValueWatch = new List<string>();

        /// <summary>Rows from the ND-500 P-watch on the swapper's nine EILPHSNO reject sites.</summary>
        private readonly List<string> _uwPcWatch = new List<string>();

        /// <summary>Gated microword state trace over the swapper's descriptor-building region.</summary>
        private RetroCore.CPU.Microcode.ND5000UC.MicroStateTrace _uwTrace;
        private bool _uwTraceDone;
        /// <summary>Stage 1 of the trace trigger: the swapper has read the failing message (N5STA=6).</summary>
        private volatile bool _uwStage1;
        /// <summary>Count of context-block P reads made while the CPU is parked at Mpc 0o647 (the C# stand-in 3START fingerprint).</summary>
        private int _uwCtxReadsAtPark;

        private void DumpMbBank(string tag)
        {
            // Raw PHYSICAL word read by BYTE address - the 5MPM window is physical memory,
            // so it must NOT go through the resident MMU mapping used for the symbols above.
            ushort RawW(uint byteAddr) { try { return _machine.mem.ReadMemory32W(byteAddr, false); } catch { return 0xDEAD; } }
            try
            {
                var nd100 = _machine?.Dbg_Cpu;
                if (nd100 == null) return;
                // The 5MBBANK/5FPMAILBOX half needs the resident MMU mapping; the HSWPI half
                // below does not (it reads physical memory), so a missing mapping must not
                // skip the whole probe.
                if (TryFindResidentMapping(nd100, out int bPil, out bool bApt))
                {
                    ushort mbbank = nd100.Dbg_ReadVirtualWord(0x9AC, bApt, bPil) ?? 0;
                    ushort fpm = nd100.Dbg_ReadVirtualWord(0x9242, bApt, bPil) ?? 0;
                    // 5MBBANK = 5FPMAILBOX >> 6, i.e. pages-per-128KB-bank. NOT >>4.
                    //
                    // The old expression was ((fpm << 12) >> 16) = fpm >> 4, which printed
                    // "MISMATCH" on every run: 5FPMAILBOX=2129 -> 133, against a measured
                    // 5MBBANK of 33. I nearly chased that as the root cause of the pre-command
                    // N5TIMOUT, on the theory that a wrong bank register would send every
                    // mailbox access to the wrong place.
                    //
                    // THE MEASURED VALUE IS CORRECT AND THE PROBE WAS WRONG. A bank is
                    // 0x20000 = 128 KB = 64 pages of 2048 bytes, so bank = pages >> 6:
                    //   2129 >> 6 = 33  == the measured 5MBBANK, exactly.
                    // and it places the mailbox where it actually is: 2129 * 2048 = 0x428800,
                    // which is the header the station discovers from the control store.
                    //
                    // Behaviour agrees, which is the check that matters: the mailbox WORKS -
                    // 3RMICV answered repeatedly, 124,072 polls, 105 doorbell activations. A
                    // wrong bank register would have broken exactly that, so a "MISMATCH" here
                    // contradicted the machine and should have been suspected on that alone.
                    //
                    // The NPL line this models (RP-P2-N500.NPL:737, XMSINIT) is
                    // "5FPMAILBOX=:D:=0; AD SH 12; A=:5MBBANK" - the AD-pair shift decode is
                    // what was got wrong; the arithmetic above is pinned to the measured
                    // machine instead. [third harness-diagnostic artefact of 2026-08-30]
                    uint recomputed = (uint)fpm >> 6;
                    TestContext.Out.WriteLine(
                        $"----- 5MBBANK PROBE ({tag}) 5MBBANK@0o4654=0x{mbbank:X4} ({mbbank}) " +
                        $"| 5FPMAILBOX={fpm} -> XMSINIT recompute=0x{recomputed:X4} ({recomputed}) " +
                        $"{(mbbank == recomputed ? "MATCH" : "MISMATCH")} -----");
                }
                else
                {
                    TestContext.Out.WriteLine($"----- 5MBBANK PROBE ({tag}) resident half SKIPPED - no resident mapping -----");
                }

                // RIOM POINTER DISAMBIGUATION (2026-07-29).
                // The swapper's HSWPI arrives as 0x00008E30. With 5MBBANK confirmed = 33 the
                // two readings of that number are:
                //   (a) 5MPM-window BYTE offset  -> ND-100 byte 0x420000 + 0x8E30 = 0x428E30
                //   (b) ND-100 WORD address      -> ND-100 byte 0x8E30 * 2      = 0x011C60
                // (b) is what Riom.cs does today (_private + address*2, _private = 0 on the
                // octobus path). Dump BOTH so the message record identifies itself instead of
                // us guessing: the one that holds a plausible message is the right reading.
                uint swpi = St?.Servicer?.LastStartSwpInfo ?? 0;
                TestContext.Out.WriteLine($"----- HSWPI probe ({tag}) LastStartSwpInfo=0x{swpi:X8} -----");
                if (swpi != 0)
                {
                    uint asWindow = 0x420000u + swpi;   // reading (a)
                    uint asWord = swpi << 1;            // reading (b)
                    var a = new StringBuilder($"----- HSWPI 0x{swpi:X8} as WINDOW byte 0x{asWindow:X6}: ");
                    var b = new StringBuilder($"----- HSWPI 0x{swpi:X8} as WORD addr  0x{asWord:X6}: ");
                    for (uint i = 0; i < 12; i++)
                    {
                        a.Append($"{RawW(asWindow + i * 2):X4} ");
                        b.Append($"{RawW(asWord + i * 2):X4} ");
                    }
                    TestContext.Out.WriteLine(a.ToString() + "-----");
                    TestContext.Out.WriteLine(b.ToString() + "-----");
                }

                // THE REQUEST, NOT ONLY THE ANSWER (2026-09-07).
                //
                // run609 measured the swapper answering `ansSWPFU=1B ansSWPSTAT=2067B`, and the
                // console names it: `ND-500(0) error: Illegal physical segment`. `2067B` is
                // `EILPHSNO` "ILLEGAL PHYSICAL SEGMENT NUMBER" (`5P-P2-MON60.NPL:95`) - so some
                // segment NUMBER was out of range. The answer record tells us it was rejected;
                // it does not tell us WHICH number was asked for.
                //
                // `LastStartMsgBase` is the request record (`swMsg`, measured 0x00428D30 - already
                // a window byte address, unlike HSWPI which is an offset). Dumping 32 words of it
                // beside the 12-word answer puts the asked-for value and the rejection on the same
                // page, which is the whole difference between "it failed" and "it failed on THIS".
                //
                // Deliberately raw halfwords with no field names: the SWMSG field semantics per
                // function are recorded as OPEN in
                // CARVE-ANSWER-N5SWAP-FUNCTION-VOCABULARY-2026-08-17.md section 6, so naming them
                // here would be inventing a layout. Print the bytes; name them when carved.
                uint swmsg = St?.Servicer?.LastStartMsgBase ?? 0;
                TestContext.Out.WriteLine($"----- SWMSG probe ({tag}) LastStartMsgBase=0x{swmsg:X8} -----");
                if (swmsg != 0)
                {
                    var m = new StringBuilder($"----- SWMSG 0x{swmsg:X8} words: ");
                    for (uint i = 0; i < 32; i++)
                    {
                        if (i != 0 && i % 8 == 0) m.Append("| ");
                        m.Append($"{RawW(swmsg + i * 2):X4} ");
                    }
                    TestContext.Out.WriteLine(m.ToString() + "-----");
                }
            }
            catch (Exception ex) { TestContext.Out.WriteLine($"----- 5MBBANK PROBE failed: {ex.Message} -----"); }
        }

        /// <summary>
        /// Wait for the ND-100 to actually STOP, which is how a successful stop-system ends.
        /// Returns 0 when the CPU left the RUN state (OPCOM = front-panel "RUN indicator off",
        /// or HALT), -1 on timeout. This is the run-state equivalent of RunUntilAny and exists
        /// because stop-system produces NO console output to match on - see the call site.
        /// </summary>
        private int RunUntilStopped(int timeoutMs)
        {
            timeoutMs = Scaled(timeoutMs);   // host wall-clock, per RunUntilAny
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                var st = _machine?.Dbg_Cpu?.regs.runState;
                if (st.HasValue
                    && st.Value != RetroCore.CPU.ND100.Registers.STATE.RUN)
                    return 0;
                Thread.Sleep(1);
            }
            return -1;
        }

        /// <summary>
        /// Dump the per-CPU mailbox words that ST0PSYS (MP-P2-N500.NPL:3759) drives, so a
        /// stop-system that does not complete names its own reason.
        ///
        /// The shutdown handshake, straight from the NPL:
        ///   1. loop 1 (147445): for each CPU with 5ALIVE set and 5CPUTYPE=SAMSON, read X5CPU;
        ///      if it is non-zero, write 0o77 to X5CLR ("clear data tsb+cache+dump+forget
        ///      process") and CLRKICK + XKICK500.
        ///   2. loop 2 (147474): re-read X5CPU; if it equals MPACTIVE (=1, N500-SYMBOLS
        ///      MPACT=000001) poll X5CLR up to 1000 times waiting for the ND-500 to zero it
        ///      ("Functions executed ?"); CALL ERRFATAL if the count runs out.
        ///   3. BYPASS (147544): "RS5CPU" to the ACCP, then PPWFAIL on level 14 -> STUPR.
        ///
        /// NOTE the poll in step 2 is BOUNDED (L runs -1000 -> 0), so an ND-500 that never
        /// clears X5CLR cannot hang stop-system - it falls through to ERRFATAL. That is why an
        /// unclear X5CLR is a correctness gap, not the cause of a hang.
        ///
        /// Word offsets are the L07 symbols (SYMBOLS/L07/N500-SYMBOLS.SYMB.TXT): X5CPU=4,
        /// X5ACT=5, X5PRO=6, X5CLR=0o10, X5CCL=0o11 - words, so byte offset = word*2.
        /// </summary>
        private void DumpStopSystemMailbox(string tag)
        {
            try
            {
                uint ext = St?.ExtBlockBase ?? 0;
                var runState = _machine?.Dbg_Cpu?.regs.runState;
                if (ext == 0)
                {
                    TestContext.Out.WriteLine($"----- STOP-SYSTEM mailbox ({tag}) ext block UNCONFIGURED, runState={runState} -----");
                    return;
                }
                ushort RawW(uint byteAddr) { try { return _machine.mem.ReadMemory32W(byteAddr, false); } catch { return 0xDEAD; } }

                // WHICH KICKS ACTUALLY ARRIVED. The station's own Log() does not reach
                // TestContext, so "I saw no KICK 3 line" is NOT evidence that the kick never
                // came - that is the same unmatchable-marker trap that hid the stop-system
                // STALL. KickCounts is a real observable, so print it.
                var st = St;
                if (st != null)
                {
                    var kicks = new StringBuilder();
                    for (int k = 0; k < st.KickCounts.Length; k++)
                        if (st.KickCounts[k] != 0)
                            kicks.Append($"k{k}={st.KickCounts[k]} ");
                    TestContext.Out.WriteLine(
                        $"----- KICKS ({tag}) {(kicks.Length == 0 ? "NONE RECEIVED" : kicks.ToString())}"
                        + $"| droppedDisabled={st.KicksDroppedDisabled} kicksEnabled={st.KicksEnabled} -----");
                }

                // G10: did SINTRAN give up on the ACCP, and which command lost it?
                if (st != null)
                {
                    TestContext.Out.WriteLine(
                        $"----- ACCP ({tag}) commands={st.AccpCommandLog.Count} "
                        + $"unanswered={st.AccpUnansweredCount} accpIdle={st.AccpIdle} -----");
                    TestContext.Out.WriteLine(
                        string.IsNullOrEmpty(st.AccpLogAt244B)
                            ? "----- ACCP: no 244B TERMINATE seen (this is the goal state) -----"
                            : "----- ACCP 244B: " + st.AccpLogAt244B + " -----");
                }

                // CARD side. If the station saw no kick but the card TRANSMITTED one, the
                // frame is being misrouted (wrong destination station). If the card
                // transmitted none either, SINTRAN never emitted a kick at all - a very
                // different bug. This pair of counters separates the two.
                var card = _machine?.FindOctobusCard();
                if (card != null)
                {
                    TestContext.Out.WriteLine(
                        $"----- OCTOBUS TX ({tag}) frames={card.TxFrameCount} kicks={card.TxKickCount}"
                        + $" lastKickFrame=0x{card.TxLastKickFrame:X4} lastKickDest={card.TxLastKickDest}"
                        + $" route={card.TxLastKickRoute} -----");
                }

                TestContext.Out.WriteLine(
                    $"----- STOP-SYSTEM mailbox ({tag}) ext=0x{ext:X6} runState={runState}"
                    + $" X5CPU={RawW(ext + 4 * 2):X4} X5ACT={RawW(ext + 5 * 2):X4}"
                    + $" X5PRO={RawW(ext + 6 * 2):X4} X5CLR={RawW(ext + 8 * 2):X4}"
                    + $" X5CCL={RawW(ext + 9 * 2):X4} -----");
            }
            catch (Exception ex) { TestContext.Out.WriteLine($"----- STOP-SYSTEM mailbox ({tag}) failed: {ex.Message} -----"); }
        }

        // D1 prompt scripts: lines typed BLIND into the running program after the `run`
        // command, one per element, 4s of guest time apart. Needed because CODE-COVERAGE,
        // CONVERT-DOM and AUTOMAKE park on a MON 1B read WITHOUT printing any prompt text
        // (run360: zero program output before WAIT), so there is nothing to wait for - the
        // userguides' own scripted examples answer the reads in order and end with EXIT.
        // Set from RETROCORE_ND5000_RUN_INPUT (semicolon-separated) by the run step; consumed
        // once, so only the step that arms it types anything.
        private string[] _pendingRunInputLines;

        private int Step500(string cmd, int timeoutMs, params string[] prompts)
        {
            int at = ConsoleLength();
            _currentCmdLabel = cmd;
            Type(cmd);
            if (_pendingRunInputLines != null)
            {
                var lines = _pendingRunInputLines;
                _pendingRunInputLines = null;
                for (int li = 0; li < lines.Length; li++)
                {
                    // WAIT FOR THE PROGRAM TO SAY SOMETHING BEFORE ANSWERING IT.
                    //
                    // This used to be a bare RunFor(4000) - type blind, 4 s apart - because
                    // CONVERT-DOM and AUTOMAKE park on a MON 1B read WITHOUT printing any prompt,
                    // so there was nothing to wait for. That is still true for them, and the 4 s
                    // cap below preserves it exactly.
                    //
                    // But it is NOT true for every program, and run420 measured the damage:
                    // CODE-COVERAGE prints a banner and then `Program language:`, and the blind
                    // feed delivered line 1 at the `run` command BEFORE the program had asked
                    // anything. Every answer then landed one prompt early - the language was
                    // never actually answered ("Unknown language" twice), and the run looked like
                    // a program defect when it was the feeder.
                    //
                    // So: poll for console growth first and answer as soon as the program speaks,
                    // falling back to the original fixed wait if it never does. A silent program
                    // behaves exactly as before; a prompting one now gets its answers in step.
                    // WAIT FOR THE CONSOLE TO GO QUIET, not merely to produce something.
                    //
                    // First attempt waited for console GROWTH and was still wrong (run424): a
                    // program printing a multi-line banner "speaks" within 250 ms, so the answer
                    // was typed in the MIDDLE of the banner, still ahead of the prompt. The log
                    // shows it plainly - `run-input line 1/6: 'FORTRAN' (waited 250ms, console
                    // spoke)` while the prompt had not been printed yet.
                    //
                    // A program that is WAITING FOR INPUT is one that has STOPPED printing. So
                    // wait for quiet: poll until the console has not grown for `quietMs`, capped
                    // at the original 4 s so a program that never prints (CONVERT-DOM, AUTOMAKE
                    // park on MON 1B in silence) behaves exactly as it always did.
                    // PROMPT-GATED ANSWERS (corpus701, 2026-09-09): a line written as
                    // `prompt=>answer` is typed only after `prompt` has appeared on the console
                    // since this step started (up to 90 s), because the 4 s quiet cap is not
                    // enough for a program whose first words come after a page-in burst:
                    // CODE-COVERAGE was silent for more than 4 s, then printed its banner and
                    // `Program language:` - by then 'EXIT' had already been typed at the `run`
                    // command ("Unknown language", then parked on the next read). A line without
                    // `=>` keeps the quiet-wait rule below.
                    string lineToType = lines[li];
                    int gate = lineToType.IndexOf("=>", StringComparison.Ordinal);
                    int waited = 0;
                    int quiet = 0;
                    if (gate > 0)
                    {
                        string promptText = lineToType.Substring(0, gate);
                        lineToType = lineToType.Substring(gate + 2);
                        bool seen = false;
                        while (waited < 90_000)
                        {
                            RunFor(250);
                            waited += 250;
                            string sinceStep = ConsoleText();
                            if (sinceStep.Length > at && sinceStep.IndexOf(promptText, at, StringComparison.Ordinal) >= 0) { seen = true; break; }
                        }
                        TestContext.Out.WriteLine(
                            $"----- run-input line {li + 1}/{lines.Length}: '{lineToType}' after prompt '{promptText}'"
                            + $" ({(seen ? "seen" : "NOT SEEN")} after {waited}ms) -----");
                        Type(lineToType);
                        continue;
                    }
                    const int quietMs = 750;
                    int lastLen = ConsoleLength();
                    while (waited < 4000)
                    {
                        RunFor(250);
                        waited += 250;
                        int now = ConsoleLength();
                        if (now == lastLen) { quiet += 250; if (quiet >= quietMs) break; }
                        else { quiet = 0; lastLen = now; }
                    }
                    TestContext.Out.WriteLine(
                        $"----- run-input line {li + 1}/{lines.Length}: '{lineToType}'"
                        + $" (waited {waited}ms, quiet {quiet}ms) -----");
                    Type(lineToType);
                }
            }

            // SAMPLE HERE TOO. The PC/PIL sampler was first wired only into RunNd500Command, and the
            // short bring-up drives `place-domain` through THIS helper - so a 32-minute run produced
            // `place-domain=STALL` and NO histogram, and the empty histogram was about the wiring,
            // not the machine. An instrument that is absent on the path that matters is the same
            // failure as one that reports itself applied and does nothing.
            // [standoff: taxonomy #9 / #18]
            _hangPcSamples.Clear();
            _hangNd5000PcSamples.Clear();   // A2: reset with the ND-100 histogram, same window
            _hangNd5000StopModes.Clear();

            // Snapshot the interrupt counters at command entry so the histogram can report the
            // DELTA across this one command rather than a run-cumulative total.
            //
            // Why [standoff section 157/158]: the first version printed cumulative counts and they
            // were uninterpretable. raises=1645 delivered=294 over a whole run cannot distinguish
            // "the interrupt path worked throughout" from "it worked during boot and died when the
            // command hung" - and those two have opposite implications. A total accumulated across
            // a healthy phase and a stalled phase is dominated by the healthy one, which is
            // taxonomy #8: a number that cannot be RELEVANT to the question asked of it.
            // The delta over the stalled window is the measurement; the total never was.
            _irqRaisesAtStepStart = _octobus?.InputIrqRaises ?? 0;
            _irqDeliveredAtStepStart = _octobus?.InputIrqDelivered ?? 0;
            _irqDisabledAtStepStart = _octobus?.InputIrqRaisedWhileDisabled ?? 0;

            // TIME EVERY STEP. Without this, "the run took 1 h 19 m" is not a measurement of
            // anything - it cannot say whether the time went into the boot, the control-store
            // download, PLACE-DOMAIN or a program parked on input, and those have completely
            // different responses.
            //
            // Measured cost of not having it, 2026-09-03: run308 took 79 minutes and I attributed
            // the bulk to the `run` window from the numbers in my head, then "shortened" it by
            // setting RETROCORE_ND5000_PLACE_WINDOW_MS to 900000 - which is the DEFAULT that
            // `int placeWindowMs = 900_000` already holds, so the override changed nothing at all
            // and a run was killed for no gain. One elapsed-time print per step would have
            // replaced that whole guess.
            //
            // The window is printed beside the elapsed time on purpose: a step that took almost
            // exactly its window did not "run slowly", it TIMED OUT, and the two look identical
            // in a bare duration.
            var stepWatch = System.Diagnostics.Stopwatch.StartNew();
            int done = RunUntilAny(at, timeoutMs, true, prompts);
            stepWatch.Stop();
            TestContext.Out.WriteLine(
                $"----- `{cmd}` ({(done >= 0 ? "OK" : "STALL")}) "
                // PRINT THE SCALED WINDOW, NOT THE LITERAL. RunUntilAny applies Scaled()
                // internally, so `timeoutMs` here is the UNSCALED literal and printing it makes
                // an ordinary step look like an overrun: the first output of this instrument read
                // `place-domain (OK) [222.5s of 120s window]`, which is not an overrun at all -
                // the real window was 600s. The `run` line gave it away in the same output,
                // stalling at exactly 600.0s against the same "120s". An instrument that
                // misreports by a constant factor is worse than none, because it is believable.
                + $"[{stepWatch.ElapsedMilliseconds / 1000.0:F1}s of {Scaled(timeoutMs) / 1000.0:F0}s window] -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, at)));
            DumpHangPcHistogram(cmd, done);
            return done;
        }

        /// <summary>
        /// Prints where the ND-100 was executing while a monitor command was outstanding.
        /// </summary>
        /// <remarks>
        /// Octal, because SINTRAN listings are octal and the value exists to be resolved against
        /// one. ONE hot PC means a spin; a spread means progress that never reached the marker.
        /// Says so explicitly when the sampler collected nothing, so an empty histogram is never
        /// mistaken for "the ND-100 was idle".
        /// </remarks>
        /// <summary>
        /// Octobus input-interrupt counters sampled at the last <c>Step500</c> entry, so a stalled
        /// command can report the DELTA over its own window instead of a run-cumulative total.
        /// </summary>
        private long _irqRaisesAtStepStart;

        /// <summary>
        /// Companion to <see cref="_irqRaisesAtStepStart"/> - deliveries at command entry.
        /// </summary>
        private long _irqDeliveredAtStepStart;

        /// <summary>
        /// Companion to <see cref="_irqRaisesAtStepStart"/> - events latched with the enable clear.
        /// </summary>
        private long _irqDisabledAtStepStart;

        private void DumpHangPcHistogram(string cmd, int done)
        {
            // THE CONTROL CASE [standoff section 158]. This used to `return` for any command that
            // COMPLETED, so the histogram only ever existed for stalls - and a measurement with no
            // control cannot distinguish its two possible meanings.
            //
            // The hang samples concentrate ~93% on a five-word loop at 0x12C2..0x12C6 that ends in
            // an unconditional JMP -4 and reads nothing. That is either (a) a real spin, in which
            // case the address names the culprit, or (b) SINTRAN's IDLE loop, in which case the
            // monitor is BLOCKED somewhere else entirely and the address names nothing at all. The
            // output looks identical either way, with the same confident 93%.
            //
            // A successful command settles it in one line: if 0x12C2 is just as hot while commands
            // are COMPLETING, it is the idle loop and every conclusion drawn from that address is
            // void. So print a short form for completed commands too - the comparison IS the
            // measurement, and it was unavailable for as long as this method returned early.
            bool completed = done >= 0;
            if (completed && _hangPcSamples.Count == 0)
            {
                return;   // nothing sampled, nothing to compare
            }

            // THE DELTA ACROSS THIS STALLED COMMAND. Read this, not the cumulative line.
            //
            // delivered==0 here means: while this command hung, the ND-100 was never once
            // interrupted by the input controller - which, given the hang site is a register-only
            // delay loop that reads nothing (section 157), would be the whole story.
            // delivered>0 means interrupts kept arriving throughout and the ND-100 was awake and
            // choosing not to proceed, which REFUTES that account and moves the question to what
            // the driver did with them.
            if (_octobus != null)
            {
                TestContext.Out.WriteLine(
                    $"----- octobus input interrupt DURING `{cmd}` ----- "
                    + $"raises={_octobus.InputIrqRaises - _irqRaisesAtStepStart} "
                    + $"delivered={_octobus.InputIrqDelivered - _irqDeliveredAtStepStart} "
                    + $"whileDisabled={_octobus.InputIrqRaisedWhileDisabled - _irqDisabledAtStepStart}");
            }

            // A5 [2026-09-04]: THE OTHER END OF THAT SAME QUESTION. `raises=0` says nothing arrived
            // at the ND-100; these say whether anything was ever SENT, and if not, which guard
            // stopped it. Without both halves, "we never signal the answer" and "we signal and it is
            // not delivered" are the same observation - and they need opposite fixes.
            //
            // The frame word matters as much as the count: it is composed from LSysparWord1, and if
            // that was never latched the word degenerates to 0x8001, which the far end swallows
            // silently. A frame sent and ignored looks exactly like a frame never sent, unless the
            // word is printed.
            if (St != null)
            {
                var st = St!;
                TestContext.Out.WriteLine(
                    $"----- monitor-call ANSWER signalling DURING `{cmd}` ----- "
                    + $"AnswerWritten calls={st.AnswerWrittenCalls} "
                    + $"framesSent={st.AnswerWrittenFramesSent} "
                    + $"suppressed(noMailbox)={st.AnswerWrittenNoMailbox} "
                    + $"suppressed(noFabric)={st.AnswerWrittenNoFabric} "
                    + $"lastFrame=0x{st.AnswerWrittenLastFrame:X4}"
                    + (st.AnswerWrittenLastFrame == 0x8001
                        ? "  <== DEGENERATE: LSyspar never latched, this word dispatches nowhere"
                        : string.Empty));
            }

            // A2: THE ND-5000 PICTURE FIRST. It goes above the ND-100 block deliberately - this is
            // the processor the run is judging, and the ND-100 block below has an early return when
            // it has no samples, which would swallow this one. [2026-09-04]
            DumpNd5000StallPicture(cmd, completed);

            if (_hangPcSamples.Count == 0)
            {
                TestContext.Out.WriteLine(
                    $"----- ND-100 PC while `{cmd}` was outstanding: NO SAMPLES COLLECTED "
                    + "(the sampler did not run - this says nothing about the machine) -----");
                return;
            }

            var keys = new System.Collections.Generic.List<uint>(_hangPcSamples.Keys);
            keys.Sort((a, b) => _hangPcSamples[b].CompareTo(_hangPcSamples[a]));
            int total = 0;
            for (int i = 0; i < keys.Count; i++) { total += _hangPcSamples[keys[i]]; }

            // A COMPLETED command prints the short form; it exists to be COMPARED against the
            // stalled one, not read on its own. Same hot PC in both => idle loop => the address
            // is meaningless. See section 158.
            int show = completed ? 3 : 12;
            TestContext.Out.WriteLine(
                $"----- ND-100 PC while `{cmd}` was outstanding "
                + $"[{(completed ? "COMPLETED - control case" : "STALLED")}]: {total} samples, "
                + $"{keys.Count} distinct (PC,PIL) - top {show} -----");
            for (int i = 0; i < keys.Count && i < show; i++)
            {
                uint pil = keys[i] >> 16;
                uint pc = keys[i] & 0xFFFF;
                TestContext.Out.WriteLine(
                    $"    PC={Numeric.Num2Str((ushort)pc)} pil={pil}  x{_hangPcSamples[keys[i]]}");
            }

            // THE WORDS THEMSELVES, read out of live ND-100 memory around the hottest PC.
            //
            // Why this is here [standoff section 156]. The histogram names an ADDRESS, and an
            // address alone got mis-identified once already: 0x12C2 resolves in
            // `nd-500-mon-j04.prog.asm` to floating-point straight-line code with NO backward
            // branch, which cannot be a spin loop - that listing is disassembled at base 0 and a
            // LISTING address is not a LINKED address. Reading the live words needs no load base
            // and no listing, so it cannot be wrong in that particular way.
            //
            // THE CHECK TO APPLY TO THIS DUMP: a spin site MUST contain a backward branch. If
            // these words do not, the samples are not a loop and the reading is wrong - say so
            // rather than naming a routine.
            if (completed)
            {
                return;   // control case: the hot PC is the whole point, the word dump is not
            }

            uint hotPc = keys[0] & 0xFFFF;
            uint from = hotPc >= 4 ? hotPc - 4 : 0;
            var sb = new System.Text.StringBuilder();
            sb.Append($"----- live ND-100 words around the hottest PC {Numeric.Num2Str((ushort)hotPc)} "
                      + "(no load base assumed; look for a backward branch) -----");
            for (uint w = from; w <= hotPc + 8 && w <= 0xFFFF; w++)
            {
                ushort v;
                try { v = _machine.mem.ReadMemory32W(w << 1, false); }
                catch { v = 0xDEAD; }
                sb.Append($"\n    {Numeric.Num2Str((ushort)w)}  {Numeric.Num2Str(v)}"
                          + (w == hotPc ? "   <- hottest" : ""));
            }
            TestContext.Out.WriteLine(sb.ToString());
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 2+3: full operator flow over the OCTOBUS. Boots, logs in as
        // SYSTEM, enters the ND-500 monitor, runs status + start-swapper +
        // list-active-processes, and dumps the transcript + ND-5000 state. This is
        // a DIAGNOSTIC CAPTURE (soft asserts): a stall is a finding, not a red X.
        // ─────────────────────────────────────────────────────────────────────
        /// <summary>
        /// Prepended to every capture FILENAME this run writes, so a diagnostic variant of the
        /// same ladder cannot overwrite the good capture from a normal run. Empty for a normal
        /// run (filenames unchanged).
        /// </summary>
        private string _captureTagPrefix = "";

        [Test]
        public void FullFlow_Octobus_Login_Nd500_Status_StartSwapper_Capture()
        {
            RunFullOctobusLadder();
        }

        /// <summary>
        /// Arm the PC watch named by <paramref name="watchMode"/>, if it names one.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is shared</b></para>
        /// This selector used to exist TWICE: fourteen arms in the short bring-up and a
        /// copy-pasted TWO-arm subset in the full ladder. Twelve of the fourteen instruments
        /// could therefore only be armed in the bed that deliberately skips START-SWAPPER, and
        /// asking for one of them on the full ladder armed NOTHING and said so nowhere - a probe
        /// that was never armed and a probe that never matched print the same zero.
        /// One selector, both beds, and an unrecognised name is now reported instead of ignored.
        /// <para><b>The default is deliberately NOT here</b></para>
        /// Each bed keeps its own fall-through, because they differ: the short bring-up arms the
        /// swapper-handover table plus its B12 probe set, and the full ladder arms nothing at all.
        /// Moving a default in here would silently change what an existing run measures.
        /// <para><b>One table, one PIL</b></para>
        /// <c>DiagPcWatch</c> is a single global table with a single PIL setting, and every
        /// <c>Arm*Watch</c> begins by resetting it, so the modes are mutually exclusive by
        /// construction - which is why this is a chain and not a set of flags.
        /// </remarks>
        /// <param name="watchMode">
        /// The value of <c>RETROCORE_ND5000_WATCH</c>, or null when it is unset.
        /// </param>
        /// <returns>
        /// True when a named watch was armed; false when the caller should apply its own default.
        /// </returns>
        private static bool TryArmNamedPcWatch(string? watchMode)
        {
            if (string.IsNullOrEmpty(watchMode)) return false;
            if (watchMode == "swmess")
            {
                TestContext.Out.WriteLine("----- PC WATCH: 3SWMESS stampers (S3SM5), PIL filter OFF -----");
                ArmSwmessStamperWatch();
            }
            else if (watchMode == "runsw")
            {
                TestContext.Out.WriteLine("----- PC WATCH: RUNSW precondition blocks (S3SM5), PIL filter OFF -----");
                ArmRunswWatch();
            }
            else if (watchMode == "msgprint")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: message call sites + the Allocating-memory guard, PIL filter OFF -----");
                ArmMessagePrintWatch();
            }
            else if (watchMode == "lnewswap")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: LNEWSWAP's gates to ANSWER(3) (standoff 205a), PIL filter OFF -----");
                ArmLnewswapWatch();
            }
            else if (watchMode == "chswstail")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: bisect the tail of 0o163637 (standoff 185), PIL filter OFF -----");
                ArmChswsTailBisectWatch();
            }
            else if (watchMode == "chswsarm2")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: second arm of 0o163637 (standoff 184), PIL filter OFF -----");
                ArmChswsArm2Watch();
            }
            else if (watchMode == "chswsprologue")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: the callee's four-word prologue (standoff 183), PIL filter OFF -----");
                ArmChswsPrologueWatch();
            }
            else if (watchMode == "chswscallee")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: inside the callee 0o163637 (standoff 181), PIL filter OFF -----");
                ArmChswsCalleeWatch();
            }
            else if (watchMode == "chswsladder")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: CHSWS-window LADDER (standoff 180), PIL filter OFF -----");
                ArmChswsLadderWatch();
            }
            else if (watchMode == "chswsexit")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: the three CHSWS-window exits (standoff 179), PIL filter OFF -----");
                ArmChswsExitWatch();
            }
            else if (watchMode == "swload")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: MON 60 return accounting + S3SM5 auto-load path, PIL filter OFF -----");
                ArmSwapperLoadPathWatch();
            }
            else if (watchMode == "polarity")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: MON 60 return polarity (both arms + error handler), PIL filter OFF -----");
                ArmMon60PolarityWatch();
            }
            else if (watchMode == "mon60")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: MON 60 gateway + ECSLOAD retry + file-system RETURN, PIL filter OFF -----");
                ArmMon60RetryWatch();
            }
            else if (watchMode == "fs6b")
            {
                TestContext.Out.WriteLine(
                    "----- PC WATCH: file-system 0B:6B reported site 0o37603 (S3FS), PIL filter OFF -----");
                ArmFileSystem6BWatch();
            }
            else
            {
                TestContext.Out.WriteLine(
                    $"----- PC WATCH: RETROCORE_ND5000_WATCH='{watchMode}' names no known watch"
                    + " - NOTHING ARMED. A probe that was never armed reads the same as one that"
                    + " never matched, so this says so out loud. -----");
                return false;
            }
            return true;
        }

        // ─────────────────────────────────────────────────────────────────────
        // THE SHORT BRING-UP - deliberately WITHOUT status and WITHOUT start-swapper.
        //
        // WHY THIS TEST EXISTS. On this lane START-SWAPPER does not merely fail, it HANGS THE
        // MONITOR: process-status printed a full table before it and STALLS after it, and the
        // ACCP exchange dumped after STATUS and after START-SWAPPER is BYTE-IDENTICAL (19,084
        // bytes, 147 commands, unanswered=0, same closing ENKICK), so the command issues zero
        // ACCP commands and nothing crosses the octobus at all.
        //
        // Before spending more on why it hangs, the cheaper question is whether it should ever
        // have been typed. ND-60.136.04A 8.10.10.4 says of LOAD-SWAPPER: "Normally, this is done
        // automatically when the first ND-500 process is initiated by the monitor." ND-30.003.7
        // calls the MASTER-CLEAR / LOAD-CONTROL-STORE / MICRO-START / LOAD-SWAPPER /
        // START-SWAPPER / GIVE-N500-PAGES form the ADVANCED start - for diagnosis, explicitly
        // not the normal path.
        //
        // MEASURED ON THE ND500 LANE, both by this project and independently: PLACE-DOMAIN by
        // itself prints
        //     > Loading Control Store
        //     > Loading Swapper
        //     > Allocating memory - 7116B pages
        // and CAT-CAT5-B06 then runs to completion. The control store download, the swapper load
        // AND the allocation all happen without any of the advanced commands.
        //
        // The ONE genuinely required step is DEFINE-SWAP-FILE, and that is not a defect either:
        // "Definition of swap files will survive a warm start, but not a cold start"
        // (ND-60.136.04A 8.10.10.1). The swap FILE is a permanent install-time artefact; only the
        // DECLARATION dies each boot, and our packs carry no ND500-HENT:MODE to re-declare it.
        //
        // SO THIS IS A DISCRIMINATOR, not a fix. Two outcomes, both worth having:
        //   * it works  -> the octobus START-SWAPPER hang is a command nobody was supposed to
        //                  type, and the lane is not blocked at all.
        //   * it fails  -> the hang is real and independent of START-SWAPPER, and we have learnt
        //                  that at the cost of one run instead of a debugging session.
        //
        // Kept SEPARATE from the long ladder rather than replacing it, so the existing
        // START-SWAPPER capture stays available for comparison.
        // ─────────────────────────────────────────────────────────────────────

        [Test]
        public void ShortBringup_Octobus_NoStartSwapper_PlaceAndRun_Capture()
        {
            // Count SINTRAN's swapper handover from the FIRST instruction, not from the monitor
            // prompt - 5ACTSWAPPER runs at driver level 12 and can fire during boot.
            // The PC watch is ONE global table of 8 slots with ONE PIL setting, so the two
            // instruments are mutually exclusive and the choice is explicit rather than silently
            // half-applied. RETROCORE_ND5000_WATCH=swmess swaps in the 3SWMESS-stamper watch
            // (S3SM5, no PIL filter); anything else keeps the level-12 swapper-handover table.
            string watchMode = Environment.GetEnvironmentVariable("RETROCORE_ND5000_WATCH");
            // ONE selector for both beds now - see TryArmNamedPcWatch. This bed's own default,
            // the swapper-handover table plus the B12 probe set, follows below unchanged.
            if (!TryArmNamedPcWatch(watchMode))
            {
                ArmSwapperHandoverWatch();

                // B12 - ARMED LAST, AND DELIBERATELY WITHOUT A RESET.
                //
                // MEASURED THE HARD WAY, run337: I added these two addresses to
                // ArmSwmessStamperWatch and got ZERO hits from a 49-minute run. The watch had not
                // failed and the carve was not wrong - **every one of the eleven Arm*Watch() calls
                // above starts with DiagPcWatchReset(), so only the LAST one survives.** Ten of the
                // eleven are dead in this test, and the source reads as though all eleven are live.
                // A probe wiped before the run is indistinguishable in the log from a probe that
                // never matched, which is why this arms after everything else and resets nothing.
                //
                // WHAT THESE TWO READ (carved in 030-S3SM5):
                //   066064  LDA ,B -44          <- A := the value under test
                //   066065  JAZ 60 -> 066145    <- A == 0 is what becomes 153B
                //   066147  SAA 153             <- the error path itself
                // The watch logs A at the watched PC, and 066064 runs immediately before 066065, so
                // **A in the 066065 row IS the value whose zero causes the error**, and B names the
                // datafield it came from - which the symbol tables cannot give, since offset -44 is
                // shared by PECH7, SCRXR, ERRC2 and SHEAD in N500-SYMBOLS alone.
                //
                // Capacity: the handover arm uses 8 of the 12 slots, so these two fit.
                // RUN341 PROBE SET (coordinator split, 2026-09-05). RESET FIRST: the 8 handover arms
                // plus this set would be 36 of 32 slots and DiagPcWatchAdd now THROWS on overflow.
                // The handover question is not live this run, so those arms are dropped rather than
                // the sweep truncated; the INVARIANT line will read all-zero and can be ignored.
                // Pil=-1: run339 proved the sites run at PIL=1, and the filter is global.
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchReset();
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchPil = -1;
                
                // run351: THE CONOMD ALLOCATION PROBE (the legitimate A0 fix hunt). CON5OMD
                // (MP-P2-N500.NPL:147071) does `X:=OCTORING; CALL CONOMD` ONCE - the only CALL
                // CONOMD in the whole kernel listing - and stores A into 5OMDNO. Our runs get 3;
                // the microcode's GIVEINT frame math needs 8. CENTRY zeroes all 16 OMDENT entries
                // at OCSTART, so 3 cannot be a first-free scan past claimed entries: the number
                // is COMPUTED inside CONOMD. The body (026-S3IMPIT @0o040062, runtime UNSHIFTED -
                // l07-kallsyms `0x4032 T CONOM` matches the carve address exactly) reads TRA STS
                // and dispatches on a level field, so the probes bracket every decision point:
                // entry, the STS read, the two arms of the A<2 test, the computed RADD SA DP
                // dispatch (A = dispatch index), the STATX claim loop, the five error-code
                // loads, the EXIT (A = the OMD number CONOMD chose), and the CON5OMD store of
                // 5OMDNO (MP-P2 runtime = listing+0o200: store 0o147074+0o200 = 0o147274).
                // run353: probes INSIDE the OMD scan loop. run352's real call (PIL=12, one hit,
                // L=0o147273) went arm-A>=2 -> [unprobed scan 0o040116-135 chose 3] -> dispatch
                // 0o040224 (A=PIL=14o -> table entry 0o040241 -> claim 0o040245) -> success
                // return at 0o040256 (P:=L+1), NOT the 0o040311 EXIT (all those hits were
                // PIL=3 aliases of this virtual range). The scan start is T at 0o040115
                // (T := mem[mem[cell 0o040151]]); each iteration reads OMDENT(D) via
                // LDX I ,B ,X -11 at 0o040124 (B-0o11 = the OMDENT pointer array, B=0o123511
                // in run352 so base=0o123500) and compares triplet[1] (DLEVE) at 0o040130.
                // run381 PROBE SET - the 153B ("illegal address reference in monitor call")
                // answer that ends LED, PLANC, CONVERT and CODE-COVERAGE. S3SM5 addresses are
                // as-printed (no link shift). The chain in the carve:
                //   066064  LDA ,B -44     <- the tested cell (AUTOF 0o176134 when B=DBASE)
                //   066065  JAZ 60 -> 066145
                //   066145  LDD ,B -77 ; 066147 SAA 153 ; 066150 JPL I 10 -> routine at 0o62632
                //   066162  LDA ,B -44 ; 066163 JAZ 37  <- the SECOND test of the same cell
                // Registers at each hit say WHICH B (so whether -44 really is AUTOF) and which of
                // the three SAA-153 callers ran. Pil=-1: these run at PIL=1.
                // run388 SET - run386 proved the AUTOF branch (0o066065 JAZ) is NEVER taken while
                // the error exit at 0o066145/47 fires 10 times, so the 153B enters from somewhere
                // else. Bracket every word from 0o066132 to the exit plus the two JPL targets, so
                // the entry point shows up as the last site hit before 0o066145.
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C65, "153 LDD,B-77@0o066145");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C67, "153 SAA 153@0o066147");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C34, "153 test LDA,B-44@0o066064");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x6C35, "153 JAZ@0o066065");
                // run389: NC-A06 spins on MON 503B (NINSTR). SINTRAN's NINSTR (MP-P2-N500.NPL
                // @141072, runtime = listing + 0o200) marks the process I/O-wait and then either
                // moves buffered characters (BHOLD><0 -> IBMOVE) or, if the terminal datafield
                // reads NOWAIT (TDRADDR.ISTAT = -1 or -2), returns END OF FILE at once - which
                // would produce exactly the observed retry loop. These arms say which arm runs.
                //   141313 NECHO (entry to the decision)  -> runtime 0o141513
                //   141334 IF BHOLD><0                    -> runtime 0o141534
                //   141340 IBMOVE + CXRTACT (chars ready) -> runtime 0o141540
                //   141345 ELSE (no chars)                -> runtime 0o141545
                //   141355 IS IT NOWAIT -> EOF            -> runtime 0o141555
                // run391 - THE DECISIVE B12 INSTRUMENT. Every error answer SINTRAN sends an
                // ND-500 process goes through EMONICO (CC-P2-N500.NPL:361 `EMONICO: A=:D:=0;
                // T:=1; GO MONICO`), whose A register ON ENTRY *IS* the error code and whose L
                // names the caller. That beats guessing at S3SM5 sites: run389 showed the carved
                // 0o066132-0o066147 block runs 8-10 times while LED gets only 2 real 153B
                // answers, so that site is not (or not only) the source.
                // Link shift for CC-P2-N500 is +0o17, from FOUR kallsyms anchors:
                //   EMONI 0x2611=0o23021 vs listing 023002; OKMON 0x2615 vs 023006;
                //   MONIC 0x2618 vs 023011; 5OCTO 0x2779=0o23571 vs 023552.
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x2611, "EMONICO entry A=errcode@0o23021");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x2615, "OKMONICO entry@0o23025");
                // run393: run391 showed all six EMONICO entries carrying A=0 (and L=0), never
                // 0o153 - in a run that delivered two 153B answers. So the 153B does NOT come
                // through the generic error-restart path. MONICO is the common tail where
                // `FUNCV(13B) := function value` is actually stored from A (CC-P2-N500.NPL:363,
                // deep-dive reference sec 2321), and MCCO is the message hand-off after it, so
                // one of these MUST carry 0o153 - and its registers name the real writer.
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x2618, "MONICO FUNCV:=A@0o23030");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0x2624, "MCCO@0o23044");
                // run394: run392 armed NINSTR's BODY and got a REAL zero (five kallsyms anchors
                // confirm MP-P2's +0o200 shift: NORMM 0xBE77 vs listing 136767, MCHAN 0xBE86 vs
                // 137006, NOUTS 0xC217 vs 140627, NINST 0xC2BA vs 141072, XNINS 0xC2BF vs 141077)
                // while 14 MON 503B calls were made. So 503B never reaches NINSTR. These three
                // arms say where it goes instead: MCHANDEL is the entry, NORMMC is the
                // "hand it to the System Monitor" exit, NINSTR's own entry is the arm it should
                // have taken via the GOSW at listing 137342.
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBE86, "MCHANDEL entry@0o137206");
                // run396: MCHANDEL IS entered (A=MOCALL=1, L=0o135414 = the driver's
                // `ELSE IF A=5FMOCALL THEN CALL MCHANDLE` at listing 135214) but NEITHER exit
                // fires - NORMMC=0 and the NINSTR GOSW arm=0. So every call leaves through one of
                // the EARLY branches. Arm each one (listing + 0o200) and the MCNO read that feeds
                // them, so the taken branch is measured instead of guessed:
                //   137046 read MCNO   -> 0o137246     137052 IF A=2TUSED -> 0o137252
                //   137102 IF A=2CLOCK -> 0o137302     137241 IF A=N5SWAP -> 0o137441
                //   137262 IF A=CERN   -> 0o137462     137314 IF A=333    -> 0o137514
                //   137327 IF A=347    -> 0o137527     137332 range test  -> 0o137532
                //   137342 the GOSW    -> 0o137542
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBEA6, "MCH read MCNO@0o137246");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBEAA, "MCH 2TUSED?@0o137252");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBEC2, "MCH 2CLOCK?@0o137302");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBF21, "MCH N5SWAP(377B)?@0o137441");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBF32, "MCH CERN?@0o137462");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBF4C, "MCH 333/UDMA?@0o137514");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBF57, "MCH 347/5SERVER?@0o137527");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBF5A, "MCH L12 range test@0o137532");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBF62, "MCH GOSW@0o137542");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xBE77, "NORMMC (->System Monitor)@0o137167");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xC2BA, "NINSTR entry@0o141272");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xC34B, "NINSTR NECHO@0o141513");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xC35C, "NINSTR BHOLD test@0o141534");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xC360, "NINSTR chars ready@0o141540");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xC365, "NINSTR no chars@0o141545");
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchAdd(0xC36D, "NINSTR NOWAIT->EOF@0o141555");
                // run354: WHO WRITES FOMD? The scan start (run353: T=3 at 0o040115) comes from
                // resident cell 0o7343 (kallsyms FOMD), which holds garbage in the loaded image -
                // it is initialized at runtime by a writer no carved segment contains. This names
                // it with guest PC + PIL. Physical == virtual for resident low memory.
                // run357: the signature scan (run356) put FOMD at PHYSICAL word 0o207343 =
                // virtual 0o7343 + 0o200000 (the resident data bank sits one 64K-word bank up;
                // neighbours match kallsyms order: MBFRE=0o30, LOMD=0o17, FIDEN=3, OBSIZ=0o200).
                // 0o207343 = 0x10EE3.
                RetroCore.CPU.ND100.CpuND100.DiagMemWatchAddr = 0x10EE3;
                RetroCore.CPU.ND100.CpuND100.DiagMemWatchLog.Clear();
                RetroCore.CPU.ND100.CpuND100.DiagMemWatchHits = 0;
                // run355: run354 said hits=0 for the whole boot, which is a claim about the
                // instrument until the cell's value AT ARM TIME is known - if FOMD is already 3
                // here, the writer ran before this block (or the value came in with the resident
                // disk image, which never crosses WritePhysicalMemory at all).
                TestContext.Out.WriteLine(
                    $"----- FOMD@arm: phys 0o207343 = 0o{System.Convert.ToString(_machine.mem.ReadMemory32W(0x10EE3 << 1, false), 8)}, "
                    + $"LOMD 0o207344 = 0o{System.Convert.ToString(_machine.mem.ReadMemory32W(0x10EE4 << 1, false), 8)} -----");
                // run352: 400 rows filled with PIL=3 aliases of the 0o40xxx virtual range
                // before the ONE real CON5OMD-driven call fired (its count rows say hits=1,
                // but no register detail survived). Raise the cap so the real rows land.
                RetroCore.CPU.ND100.CpuND100.DiagPcWatchLogMax = 8000;
            }

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0), "ESC -> ENTER");
            Assert.That(TypeThenExpect("system", 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0), "user -> PASSWORD");
            int atPw = ConsoleLength();
            Type("");   // no password on this image
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0), "empty password -> @");

            // SET-AVAILABLE before anything ND-500 touches the machine, or @ND-500 answers
            // NO SUCH FILE NAME.
            Step500("set-avail", 60_000, "@");

            // Optional terminal type for full-screen ND-500 tools. LED-FORTRAN needs it: it builds
            // its display-database file name from the template "DDBTABLES-E<gen>:VTM", where the
            // terminal type fills the <gen> field. With the type UNSET (MON 16B GetTerminalType = 0)
            // the field stays blank, so LED opens the bare prefix "DDBTABLES-E", which matches BOTH
            // (SYSTEM)DDBTABLES-E09:VTM and -E11:VTM on the pack -> real SINTRAN answers "Ambiguous
            // file name", LED errors out and takes a segment-0 protection violation on cleanup
            // (corpus719, 2026-09-09). SET-TERMINAL-TYPE is a SINTRAN command and MUST run at the
            // "@" prompt BEFORE @ND-500 (the functional ND-500 lane does exactly this in its
            // prePlaceCommands; measured 2026-09-01: type 93 = TDV-2200 -> LED reaches "LED:" and
            // exits clean; type 0 -> LED asks "What is your terminal type?"). Ronny: 93 for TDV, 6
            // for VT100 (only if the image's DDBTABLES generation carries that type).
            // The value is the SET-TERMINAL-TYPE argument list. A bare number (e.g. "93") targets the
            // CALLER's terminal via the `,,<type>` form - but on the octobus lane the ND-500 process
            // reads its type with MON 16B GetTerminalType(deviceNumber=1) = "the console" (device 1),
            // which real SINTRAN keeps at a pre-set type independent of the caller's terminal. So to
            // reach it, pass the device explicitly, e.g. RETROCORE_ND5000_TERM_TYPE="1,93" -> the
            // command `set-terminal-type 1,93`. If the value already contains a comma it is used as
            // the full argument; otherwise it is wrapped as `,,<value>` (the caller's terminal).
            string? termType = Environment.GetEnvironmentVariable("RETROCORE_ND5000_TERM_TYPE");
            if (!string.IsNullOrEmpty(termType))
            {
                string ttArg = termType.Contains(',') ? termType : $",,{termType}";
                Step500($"set-terminal-type {ttArg}", 60_000, "@");
            }

            // THE LIVE START ROUTE (B25, 2026-09-26). Ronny starts a domain from the SINTRAN `@`
            // prompt - `@nd led-fortran` - which is SINTRAN's own "run an ND-500 domain" command
            // (~20 examples in the Linker manual). It is NOT the monitor route below (`nd-500`,
            // define-swap-file, place-domain, run), and B25 was reported on the live route only:
            // the monitor route ran LED-FORTRAN-A01 to MON 0B on a copy of the live pack. So the
            // two routes are different experiments and this harness must be able to run either.
            // RETROCORE_ND5000_AT_COMMAND="nd led-fortran" types exactly that at `@`, feeds
            // RETROCORE_ND5000_RUN_INPUT the same way `run` does, waits for the `@` prompt to
            // come back, prints the same completion verdict, and returns - the monitor steps are
            // skipped because the live route never types them (the pack must already carry a
            // usable swap-file definition, as Ronny's does: it answers "Swap file already
            // defined" to the harness's define-swap-file).
            string? atCommand = Environment.GetEnvironmentVariable("RETROCORE_ND5000_AT_COMMAND");
            if (!string.IsNullOrWhiteSpace(atCommand))
            {
                string atDomain = Environment.GetEnvironmentVariable("RETROCORE_ND5000_DOMAIN") ?? atCommand;
                int atWindowMs = 900_000;
                {
                    string? raw = Environment.GetEnvironmentVariable("RETROCORE_ND5000_PLACE_WINDOW_MS");
                    if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, out int parsedAt) && parsedAt > 0)
                        atWindowMs = parsedAt;
                }
                string atRunInput = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RUN_INPUT");
                if (!string.IsNullOrEmpty(atRunInput))
                    _pendingRunInputLines = atRunInput.Split(';');
                TestContext.Out.WriteLine($"----- LIVE ROUTE: typing `{atCommand}` at the @ prompt (no nd-500 / define-swap-file / place-domain / run) -----");
                int atDone = Step500(atCommand, atWindowMs, "@");
                TestContext.Out.WriteLine(Nd5000StateLine("after AT-COMMAND (live route)"));
                DumpSwapperHandoverWatch("after AT-COMMAND (live route)");
                DumpPageFaultInstruments("after AT-COMMAND (live route)");
                DumpProgramCompletionVerdict(atDomain, atDone);
                DumpConsole("octobus-atcommand");
                ClassifyConsoleAndReport();
                return;
            }

            int atNd5 = ConsoleLength();
            Type("nd-500");
            int nd5 = RunUntilAny(atNd5, 60_000, "N500:", "ND-5000:");
            TestContext.Out.WriteLine($"----- @nd-500 ({(nd5 >= 0 ? "OK" : "STALL")}) -----");
            TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atNd5)));
            if (nd5 < 0)
            {
                DumpConsole("octobus-shortbringup-no-monitor");
                Assert.Pass("captured: the ND-500 monitor did not answer at all - nothing below could run");
            }

            // THE ONE REQUIRED COMMAND, AND IT NEEDS A PACK THIS HARNESS DOES NOT DEFAULT TO.
            //
            // CORRECTED 2026-08-28. This comment used to read "this pack ships
            // (SYSTEM)SWAP-FILE:DATA, contiguous, 2000 pages - verified with ndfs". That is true
            // of the DOMs pack and FALSE of the pack this harness picks on its own. Measured with
            // `ndtool -t`:
            //   F:\ND\SINTRAN-L - 2026\HDD\BIGDISK0-L.IMG  (the default)
            //       no SWAP-FILE, no CPU-STAT, no DESCRIPTION-FILE - only SWAPPER-K:PSEG/:DSEG
            //   D:\BIGDISK0-L-DOMS.IMG   and   D:\BIGDISK0-L-CPUSTAT.IMG
            //       (SYSTEM)CPU-STAT:DOM, (SYSTEM)SWAP-FILE:DATA 2000 pages, and on the DOMs
            //       one (SYSTEM)DESCRIPTION-FILE:DESC - but CONTROL-STORE:DATA is 147456 bytes,
            //       which is the CLASSIC ND-500 store. Placing a domain on that pack over the
            //       octobus answers "Error when loading Control Store. Microprogram error:
            //       Wrong microprogram" - MEASURED 2026-08-28, not predicted.
            //
            // THE PACK THAT HAS BOTH, and the one to run this test with:
            //   DOMS-CSFIX.IMG   CONTROL-STORE:DATA 262144 bytes (128 pages, the ND-5000 store)
            //                    plus CPU-STAT:DOM, SWAP-FILE:DATA and DESCRIPTION-FILE:DESC.
            //   RETROCORE_ND5000_PACK=<path>\DOMS-CSFIX.IMG
            //
            // NO STOCK PACK ON THIS BOX CARRIES BOTH. The ND-5000 microcode lives on the
            // BIGDISK0-L pack that has no domains, and every pack with domains carries the
            // classic store - so DOMS-CSFIX is a BUILT artefact (the ND-5000 CONTROL-STORE:DATA
            // put onto a copy of the DOMs pack with ndtool). If it is missing, rebuild it; do
            // not substitute a stock DOMs pack and read "Wrong microprogram" as a machine fault.
            //
            // WHY THIS MATTERED MORE THAN A WRONG COMMENT. A 2026-08-27 capture of this test shows
            // define-swap-file succeeding and place-domain printing "> Loading Control Store" and
            // "> Loading Swapper"; the 2026-08-28 capture shows NO SUCH FILE NAME for both. Same
            // code, same source pack refresh - the difference is which pack the run was pointed at.
            // Comparing those two transcripts as if they were the same experiment would have
            // produced a confident, entirely false regression story.
            //
            // DESCRIPTION-FILE is not optional garnish either: a domain is registered in the
            // pack's DESCRIPTION-FILE:DESC, so BIGDISK0-L-CPUSTAT.IMG - which has CPU-STAT and
            // SWAP-FILE but NO description file - answers NO SUCH DOMAIN for a domain whose
            // segments are demonstrably present.
            //
            // The monitor DEFAULTS a swap file's type to :SWAP, and this file is :DATA, so the
            // type has to be given explicitly - the bare name answers NO SUCH FILE NAME for a
            // file that is present and healthy.
            // SKIPPABLE ON PURPOSE (2026-08-29) - RETROCORE_ND5000_SKIP_SWAPFILE=1.
            //
            // THE DISCRIMINATOR THIS EXISTS FOR. On 2026-07-31 this same lane, with NO swap file on
            // the pack at all, got FURTHER than it does with one:
            //     > Loading Control Store
            //     > Loading Swapper
            //     > Allocating memory - 7110B pages
            //     SWAPPING SPACE NOT AVAILABLE
            // (NDInsight\SINTRAN\ND5000\NLL-INSTALL-SWAPFILE-UNBLOCKED-5SWAP-PROTECT-VIOLATION-2026-07-31.md)
            // Tonight, WITH a swap file successfully defined, the run stalls after
            // "> Loading Swapper" and never prints "> Allocating memory" at all.
            //
            // So the allocation announcement happens BEFORE the swap file is consumed - a run with
            // no swap file reaches it and then fails fast with a clean error 553. Getting LESS far
            // with a working swap file than without one is the thing to explain, and skipping the
            // define is how to ask the question:
            //   * reaches "> Allocating memory" then SWAPPING SPACE NOT AVAILABLE
            //         -> the bring-up is fine and the stall is in the swap-file path
            //   * still stalls after "> Loading Swapper"
            //         -> the July result did not come from this code path, and the difference is
            //            somewhere else entirely (pack, command, or a regression since)
            // Either outcome is worth one run, which is the same reason the no-START-SWAPPER
            // variant of this test exists.
            bool skipSwapFile =
                Environment.GetEnvironmentVariable("RETROCORE_ND5000_SKIP_SWAPFILE") == "1";
            if (skipSwapFile)
            {
                TestContext.Out.WriteLine(
                    "----- DEFINE-SWAP-FILE SKIPPED (RETROCORE_ND5000_SKIP_SWAPFILE=1) -----");
                TestContext.Out.WriteLine(
                    "Expecting '> Allocating memory' then SWAPPING SPACE NOT AVAILABLE if the "
                    + "bring-up itself is healthy - see the note above this block.");
            }
            else
            {
                int atDef = ConsoleLength();
                Type("define-swap-file");
                RunUntilAny(atDef, 60_000, "name", "NAME", "N500:", "ND-5000:");
                Step500("swap-file:data", 120_000, "N500:", "ND-5000:");

                // FAIL THE PRECONDITION LOUDLY RATHER THAN CAPTURING A MEANINGLESS RUN.
                //
                // Without this the test sails on, place-domain answers DESCRIPTION FILE ERROR, `run`
                // answers NO WELL DEFINED PROGRAM IN MEMORY, and the transcript looks like a machine
                // that failed to bring up the ND-5000 - when in fact nothing about the bring-up was
                // ever exercised. That is the worst kind of capture: it has the shape of evidence.
                if (ConsoleText().Substring(System.Math.Max(0, atDef)).Contains("NO SUCH FILE NAME"))
                {
                DumpConsole("octobus-shortbringup-wrong-pack");
                Assert.Inconclusive(
                    "WRONG PACK, not a machine failure: (SYSTEM)SWAP-FILE:DATA is not on the "
                    + "mounted image, so nothing below this line exercises the bring-up at all. "
                    + "Re-run with RETROCORE_ND5000_PACK pointed at DOMS-CSFIX.IMG - the only "
                    + "pack carrying SWAP-FILE:DATA, CPU-STAT:DOM, DESCRIPTION-FILE:DESC AND the "
                    + "262144-byte ND-5000 CONTROL-STORE:DATA (all verified with ndtool -t). A "
                    + "stock DOMs pack has the domains but the CLASSIC 147456-byte store, and "
                    + "answers 'Wrong microprogram' instead. See the note above this check.");
                }
            }

            // 300s. PLACE-DOMAIN is doing the WHOLE bring-up here - control store download over
            // the octobus (128 CMWWC blocks), swapper load, then the allocation - so it is the
            // slowest single command in this test by a wide margin. Flagging it a stall at 60s
            // would report a working sequence as broken, which is exactly what happened to
            // `status` on this harness before its timeout was raised.
            // 900s, RAISED from 300s (2026-08-27). At 300s this was flagged STALL while the
            // machine was demonstrably WORKING: the swapper had started (startSeen=1,
            // startMicfu=23B, startTaken=True), written 13 pages via PHYSWR and had a MON 377B
            // answered. "Did not finish in the window" and "hung" are different claims and 300s
            // could not tell them apart. On this lane PLACE-DOMAIN does the ENTIRE bring-up -
            // a 128-block control-store download over the octobus, the swapper load, the
            // allocation, then the domain - so it is by far the slowest command in the test.
            // WHICH domain to place. Default `cpu-stat` keeps every existing run identical;
            // set RETROCORE_ND5000_DOMAIN to place a different one.
            //
            // Why this override exists [standoff section 153]. The open question on item 1 is
            // what a domain with STALE `(dir:user)` segment names does when its segments are
            // opened - ND-60.136.04A ch.11 puts that strictly AFTER name resolution, so it is a
            // stage no run has ever reached: the one measurement we have (LIST-DOMAIN answering
            // with a start address, 2026-08-01) proves the description file PARSES and stops
            // there, because that pack's swapper never started.
            //
            // `DOMS-CSFIX.IMG` is the first pack that can reach the stage, and it happens to
            // carry the exact specimen - domain `LED-B03` is registered in DESCRIPTION-FILE:DESC
            // with segment records naming `(211160B03-XX-01D:FLOPPY-USER)LED-B03`, while the
            // actual files sit on `(SYSTEM)` as `LED-B03:PSEG` (110 pages) and `:DSEG` (193
            // pages). Stale name, present file: precisely the case ND-30.003.007:4607 describes.
            // So `RETROCORE_ND5000_DOMAIN=LED-B03` asks the machine the question directly, with
            // no floppy and no installer ladder.
            string placeDomain =
                Environment.GetEnvironmentVariable("RETROCORE_ND5000_DOMAIN") ?? "cpu-stat";

            // WINDOW for the two slow commands only. Default 900_000 leaves every existing run
            // unchanged; RETROCORE_ND5000_PLACE_WINDOW_MS shortens just these two.
            //
            // Why a SEPARATE knob rather than RETROCORE_HARNESS_TIMEOUT_SCALE. The scale is global,
            // and the windows in this test need to move in OPPOSITE directions: boot (300 s) and
            // `@nd-500` (60 s) must stay generous - entering the monitor performs the whole
            // 128-block control-store download - while these two need to be SHORT so the run fits
            // inside the background runner's ~22-minute cut-off, which yields an EMPTY transcript
            // rather than a truncated one. Measured: scale 0.5 keeps `@nd-500` working but the run
            // overruns; scale 0.25 fits but gives `@nd-500` only 15 s, and it stalled there - a
            // step BEFORE the one under test, so the run said nothing about the domain at all.
            // One knob cannot do both jobs. [recipe doc, all-or-nothing instrument note]
            int placeWindowMs = 900_000;
            {
                string? raw = Environment.GetEnvironmentVariable("RETROCORE_ND5000_PLACE_WINDOW_MS");
                int parsed;
                if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, out parsed) && parsed > 0)
                    placeWindowMs = parsed;
            }

            // AUTOF EXPERIMENT (2026-09-06, B11/B12/B21). Every K=1 answer in a PLANC run is
            // ONE call - 321B - answered FUNCV=153B "illegal address reference in monitor call";
            // LED's 50B gets the same 153B. The S3SM5 GLAPP site returns 153B when AUTOF
            // (0o176134) is zero, and AUTOF is written only by MON 60B fn 22B SET-ERRFLAG, which
            // the ND-500 monitor program issues from exactly two command arms: AUTOMATIC-ERROR-
            // MESSAGE and RESET-AUTOMATIC-ERROR-MESSAGE (mon60-callersB-ERRFL). So: issue the
            // command before place-domain and watch whether 321B/50B stop answering 153B.
            if (Environment.GetEnvironmentVariable("RETROCORE_ND5000_AUTO_ERRMSG") == "1")
            {
                Step500("automatic-error-message", 60_000, "N500:", "ND-5000:");
            }
            int placeDone = Step500($"place-domain {placeDomain}", placeWindowMs, "N500:", "ND-5000:");
            TestContext.Out.WriteLine(Nd5000StateLine("after PLACE-DOMAIN (short bring-up)"));
            DumpSwapperHandoverWatch("after PLACE-DOMAIN");
            DumpPageFaultInstruments("after PLACE-DOMAIN");

            // AN INVARIANT READ AT ONE POINT CANNOT SEE A CONDITION THAT EXISTS AT ANOTHER.
            //
            // Measured on run323, the invariants' own first run: the DITBASE check reported OK
            // with both values 0x000D9000, and I had predicted it would report VIOLATED. It was
            // not that B17 had gone away - the SAME log shows DITBASE=0x00074000 obsDIT=0x000D9000
            // after place-domain, and the two only converge later. The check was placed where its
            // condition no longer exists, so its OK said nothing about B17 at all.
            //
            // That is taxonomy failure 2, "wrong clock" - reading a source that cannot contain the
            // answer - committed inside a mechanism built to stop exactly this. Hence a reading
            // here as well, and the mandatory label saying WHEN each reading was taken.
            DumpInvariantChecks("after PLACE-DOMAIN");

            DumpAccpExchange("shortbringup-after-place");

            // Marker = the monitor prompt AFTER the program exits (RunUntilAny searches from the
            // step's start, so the prompt already on screen cannot match). "CPU type" (CPU-STAT's
            // first output line) was in this set from the A0 era, when no program ever finished
            // inside a window and an early marker at least captured output - post-A0 (FOMD=8,
            // runs complete in seconds) it CUT THE CAPTURE 2.4s in, while CPU-STAT was still
            // printing, and the MON 0B check below then read "NEVER EXITED" for a program that
            // was merely mid-report (runs 359/360). This is the B13 defect: a marker that can
            // match before completion makes the completion check lie. [B13]
            // Arm the per-program input script (see _pendingRunInputLines): e.g.
            // RETROCORE_ND5000_RUN_INPUT='EXIT' for AUTOMAKE, or a ;-separated answer list.
            string runInput = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RUN_INPUT");
            if (!string.IsNullOrEmpty(runInput))
                _pendingRunInputLines = runInput.Split(';');
            int runDone = Step500(RunCommand, placeWindowMs, "N500:", "ND-5000:");
            TestContext.Out.WriteLine(Nd5000StateLine("after RUN (short bring-up)"));

            // DID THE PROGRAM ACTUALLY RUN? The step verdict above CANNOT answer that. [B13]
            //
            // Step500 returns OK when any of its markers appears, and two of the three markers it
            // is given for `run` are the monitor prompt, which is on screen whether or not the
            // program executed. On run307 the truncated fragment "CPU type" matched and the step
            // said OK for a cpu-stat that printed 2 of its 9 documented fields, left the second
            // one blank, and never exited. The whole eight-program DOM queue was reported clean on
            // verdicts of that kind while NOT ONE program completed.
            //
            // A program ran when it reached MON 0B (ExitFromProgram) and is not still parked. The
            // three signals below are what the machine can actually tell us, and they are printed
            // SEPARATELY rather than reduced to one word, because "did not exit" and "still in the
            // swapper" are different failures with different causes.
            DumpProgramCompletionVerdict(placeDomain, runDone);
            SaveMountedPackIfAsked("after RUN (short bring-up)");

            // THE TRAP CENSUS MUST BE READ AFTER `run`, NOT ONLY AFTER `place-domain`. [T5]
            //
            // This call was missing and it is the whole of standoff 265/266. The census was
            // emitted once, at :4612 right after PLACE-DOMAIN, under the heading "TRAPS BY
            // CONDITION (whole run)" - and the program has not executed a single instruction at
            // that point. Every trap a DOMAIN raises happens during THIS step, so the report
            // said "none" and was correct about the moment it was taken and wrong about the
            // words it printed.
            //
            // Settled from run308's own output rather than by argument, which is why five
            // earlier attempts missed it - they were all hunting a counting bug:
            //   report:  cpu#56481639 ... [rawPV=0 arr#62913850 self#56481639] none
            //   raises:  3 x "RaiseTrap onCpu#56481639 cond=PGF raw=0x...4000000000 bit=38
            //                 willCount=True"
            //   state:   trapsAttempted=3 trapsPosted=3   (in the AFTER-RUN state line)
            // Same instance (self# == onCpu#), bit 38 in range, report loop bounded at 64 - so
            // nothing was miscounted. The three page faults simply had not happened yet.
            //
            // Keep the after-PLACE-DOMAIN call as well: the two together say WHICH step raised
            // what, and that distinction is the reason for a per-condition census at all.
            DumpPageFaultInstruments("after RUN");

            DumpAccpExchange("shortbringup-after-run");

            DumpConsole("octobus-shortbringup");

            TestContext.Out.WriteLine(
                $"OUTCOME(short bring-up): nd-500={(nd5 >= 0 ? "OK" : "STALL")} "
                + $"place-domain={(placeDone >= 0 ? "returned" : "STALL")} "
                + $"run={(runDone >= 0 ? "returned" : "STALL")} "
                + $"startMessagesSeen={St?.Servicer?.StartMessagesSeen ?? 0}");

            // WHO ZEROES SWPINFO - dumped HERE, at the very end, because a capture and a
            // dump have two different lifetimes. The first attempt printed this beside the
            // 5ACTSWAPPER probe, which fires part-way through: the list held five writers and
            // both of the ones that matter - the zero-writes landing immediately before
            // LNEWSWAP's gate reads zero - happen AFTER that point and were never printed.
            // Reachability was checked and lateness was not. [standoff 220]
            //
            // Every stack captured so far runs ExecuteDecodedInstruction -> Instructions.<op>
            // -> WriteEL -> WritePhysicalMemory, so these are GUEST INSTRUCTIONS and not our
            // C# clearing a message block - which was a live suspicion until the stacks
            // settled it, and is now dropped.
            var ramw = _watchRam?.WatchWriteLog;
            TestContext.Out.WriteLine($"----- RAM-OBJECT writers of offset 0x8DBA (all ports): {ramw?.Count ?? 0} -----");
            if (ramw != null) { for (int ri = 0; ri < ramw.Count; ri++) { TestContext.Out.WriteLine($"--- ram writer #{ri + 1} ---"); TestContext.Out.WriteLine(ramw[ri]); } }
            // B11/B21 TRAP-HANDLER PROBE (2026-09-06). PLANC prints "ND 500 TRAP NO. 7634B" for
            // what our CPU raised as STU (bit 28 = 34B). The number it prints comes from a slot in
            // the ENTT frame we build at THA+256, or from the vector. Dump the vector entries
            // 24..35, the frame's header + first 40 args, and the first 64 bytes of the STU
            // handler, all through the ND-5000's own translation, so the slot can be matched to
            // the printed value instead of guessed. Reads after MON 0B may fault (process torn
            // down) - a zero row then means "unmapped", not "zero".
            // READ FOR INSPECTION, NEVER THROUGH THE CPU'S FAULTING PATH. MEASURED 2026-09-26
            // (b25-run2, the RAISED-WHILE-PARKED stack on the bridge's TRAP line): this probe used
            // ReadVirtualMemory32, which translates exactly like the running program - so after
            // MON 0B, with the domain torn down, vector[28] read as 0 and the sixteen "STU handler"
            // reads at 0x00..0x3C each raised a real 44B protect violation that the bridge posted
            // to SINTRAN as a trap of the process. Fifteen phantom traps per LED run, recorded in
            // two bug notes as a possible CPU defect. The inspection route records and refuses;
            // a dash in the row means "does not translate", not "zero".
            try
            {
                var tcpu = _att?.Cpu;
                if (tcpu != null && tcpu.regs.THA != 0)
                {
                    string Peek(uint va)
                        => tcpu.TryTranslateDataForInspection(va, out uint pa)
                            ? tcpu.ReadPhysicalWord32ForInspection(pa).ToString("X8")
                            : "--------";
                    uint tha = tcpu.regs.THA;
                    TestContext.Out.WriteLine($"----- TRAP-HANDLER PROBE THA=0x{tha:X8} (inspection reads; -------- = unmapped) -----");
                    var vb = new System.Text.StringBuilder("  vector[24..35]:");
                    for (int t = 24; t <= 35; t++) vb.Append($" [{t}]=0x{Peek((uint)(tha + t * 4))}");
                    TestContext.Out.WriteLine(vb.ToString());
                    uint frame = tha + 256;
                    for (int row = 0; row < 7; row++)
                    {
                        var fb = new System.Text.StringBuilder($"  frame+0x{row * 32:X3}:");
                        for (int k = 0; k < 8; k++) fb.Append($" {Peek((uint)(frame + row * 32 + k * 4))}");
                        TestContext.Out.WriteLine(fb.ToString());
                    }
                    if (tcpu.TryTranslateDataForInspection(tha + 28 * 4, out uint h28pa))
                    {
                        uint h28 = tcpu.ReadPhysicalWord32ForInspection(h28pa);
                        var hb = new System.Text.StringBuilder($"  STU handler @0x{h28:X8} bytes:");
                        for (int k = 0; k < 16; k++) hb.Append($" {Peek((uint)(h28 + k * 4))}");
                        TestContext.Out.WriteLine(hb.ToString());
                    }
                    else
                    {
                        TestContext.Out.WriteLine("  STU handler: vector[28] does not translate (process torn down)");
                    }
                }
            }
            catch (Exception tex) { TestContext.Out.WriteLine($"  trap-handler probe read failed: {tex.GetType().Name}: {tex.Message}"); }
            // FOMD writer log (run354+): every write to resident 0o7343 with guest PC + PIL.
            TestContext.Out.WriteLine(
                $"----- FOMD (0o7343) WRITERS: hits={RetroCore.CPU.ND100.CpuND100.DiagMemWatchHits} "
                + $"end-of-run value=0o{System.Convert.ToString(_machine.mem.ReadMemory32W(0x10EE3 << 1, false), 8)} -----");
            // run356: virtual 0o7343 is NOT physical 0o7343 (run355: phys cell = raw disk
            // content 0o140007, watch hits=0, while the live scan read FOMD=3) - the resident
            // page holding the octobus driver variables is mapped elsewhere. Find its physical
            // home by signature: FOMD=3 immediately followed by LOMD=0o17 (kallsyms order
            // 0xEE3 FOMD, 0xEE4 LOMD), scanning the low 2 MB. Neighbour words are printed so a
            // false positive is visible (0xEE5 FIDEN should follow non-zero, 0xEE1/0xEE2 =
            // MBPOO/MBFRE precede).
            TestContext.Out.WriteLine("----- FOMD SIGNATURE SCAN (word pair 3,0o17) -----");
            for (uint w = 0; w < 0x100000; w++)
            {
                if (_machine.mem.ReadMemory32W(w << 1, false) == 3
                    && _machine.mem.ReadMemory32W((w + 1) << 1, false) == 0x0F)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append($"  candidate phys word 0o{System.Convert.ToString(w, 8)}:");
                    for (int k = -2; k <= 5; k++)
                    {
                        uint ww = (uint)(w + k);
                        sb.Append($" [{k:+0;-0}]=0o{System.Convert.ToString(_machine.mem.ReadMemory32W(ww << 1, false), 8)}");
                    }
                    TestContext.Out.WriteLine(sb.ToString());
                }
            }
            var fomdw = RetroCore.CPU.ND100.CpuND100.DiagMemWatchLog;
            for (int fi = 0; fi < fomdw.Count; fi++) TestContext.Out.WriteLine("  " + fomdw[fi]);
            var probe = _octobus.SnapshotCellProbe();
            TestContext.Out.WriteLine($"----- CELL PROBE 0x428DBA (R/W, with bank identity): {probe.Count} -----");
            for (int pi = 0; pi < probe.Count; pi++) { TestContext.Out.WriteLine("  " + probe[pi]); }
            // WHO ANSWERED THE MON CALLS - the question CLAUDE.md says to ask before believing any
            // "it runs" claim, and now also the fork standoff 228 turns on. Seen vs Taken is the only
            // way to tell a FORWARDED restart from a canned answer: they are indistinguishable from
            // SINTRAN's side, which just sends another one. Seen > Taken IS the gap.
            var svc = St?.Servicer;
            if (svc != null)
            {
                TestContext.Out.WriteLine($"----- MON RESTARTS: Seen={svc.MonitorCallRestartsSeen} "
                    + $"Taken={svc.MonitorCallRestartsTaken} "
                    + $"gap={svc.MonitorCallRestartsSeen - svc.MonitorCallRestartsTaken} -----");
                var mal = svc.MonAnswerLog;
                TestContext.Out.WriteLine($"----- MON-ANSWER LEDGER (call, argc, target message): {mal.Count} -----");
                for (int mi = 0; mi < mal.Count; mi++) TestContext.Out.WriteLine("  " + mal[mi]);
            }

            var stacks = _octobus.SnapshotWriterStacks();
            TestContext.Out.WriteLine($"----- writers of 0x428DB8 (END OF RUN): {stacks.Count} captured -----");
            for (int si = 0; si < stacks.Count; si++)
            {
                TestContext.Out.WriteLine($"--- writer #{si + 1} ---");
                TestContext.Out.WriteLine(stacks[si]);
            }


            // EVERY CONSOLE LINE GETS CLASSIFIED, AND AN UNREAD LINE FAILS THE RUN.
            //
            // This runs LAST on purpose. Every dump above is already written by the time it
            // executes, so a failing verdict costs nothing in evidence - the capture is complete
            // whichever way this goes. That ordering is the whole reason a hard verdict is safe
            // here where it would not have been earlier in the method.
            //
            // WHY IT EXISTS. On 2026-09-04 this harness reported the eight-program DOM queue as
            // running clean while 22 defects sat in its own transcripts, four of them firing in
            // EVERY run - including "ND-5000 timeout: ACCP was terminated; Microprogram has
            // stopped" on the very first @nd-500, before any command is typed. Nothing was
            // hidden; nobody had read the lines. See Emulated.Tests\ND100\ConsoleLineClassifier.cs.
            // A1's VERIFY, printed by the harness rather than left to be grepped out of a
            // multi-megabyte trail. Deliberately BEFORE ClassifyConsoleAndReport, which throws on
            // an unclassified console line - a table that only prints on a clean run is useless on
            // exactly the runs worth reading.
            var costBridge = _att?.Bridge;
            if (costBridge != null)
                TestContext.Out.WriteLine(costBridge.MonitorCallCostTable());

            // B12 - DUMP THE PC WATCH AT END OF RUN, NOT ONLY AFTER PLACE-DOMAIN.
            //
            // MEASURED, run338: the only watch dump ran "after PLACE-DOMAIN" (log line 145) while
            // the MON 50B it exists to observe happened during `run` (log line 2,148,993). The
            // hits=0 in that dump therefore said nothing - the probe's final counts died with the
            // process. This is taxonomy failure 2, "wrong clock": a reading taken where the
            // condition cannot yet exist, inside the very mechanism built to catch it. The
            // harness's own A5 comment block records the identical mistake for the DITBASE check.
            DumpSwapperHandoverWatch("END OF RUN - B12 probe final counts");

            // RAW WORDS for the address adjudication (coordinator request, run343). NPL listing
            // addresses are statement-level, not word-exact; one dump of the real words ends the
            // per-arm guessing. Same reader and same caveat as the hottest-PC dump: physical low
            // memory, no load base assumed.
            // (for-loop over parallel arrays, not foreach-over-tuples - house style.)
            // The N500TMR region is RESIDENT, so the physical read is the real code. The B12
            // writer region is S3SM5 - PAGED - so its physical read shows whatever resident word
            // shares the address; it is dumped anyway, labelled, as the cross-check.
            uint[] dumpLo = { 0xB020u, 0xD468u };
            uint[] dumpHi = { 0xB050u, 0xD478u };
            string[] dumpTag =
            {
                "N500TMR region 0o130040..0o130120 (RESIDENT - real code)",
                "B12 writer region 0o152150..0o152170 (S3SM5 is PAGED - this physical read is NOT its code)",
            };
            for (int d = 0; d < dumpLo.Length; d++)
            {
                var wsb = new System.Text.StringBuilder($"----- raw ND-100 words: {dumpTag[d]} -----");
                for (uint w = dumpLo[d]; w <= dumpHi[d]; w++)
                {
                    ushort v;
                    try { v = _machine.mem.ReadMemory32W(w << 1, false); }
                    catch { v = 0xDEAD; }
                    wsb.Append($"\n    {System.Convert.ToString(w, 8)}  {System.Convert.ToString(v, 8).PadLeft(6, '0')}");
                }
                TestContext.Out.WriteLine(wsb.ToString());
            }

            ClassifyConsoleAndReport();
        }

        /// <summary>
        /// Classifies every line of the run's console text and decides the test's verdict from it.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this replaced an unconditional <c>Assert.Pass</c></b></para>
        /// The old ending was <c>Assert.Pass("captured - see the transcript")</c>, on the reasoning
        /// that a capture harness should not turn a useful negative into a red X. That reasoning is
        /// still right about the DUMPS - and they all run before this point - but an unconditional
        /// pass was read as "the run was fine" over and over. A verdict is only worth what it
        /// literally tests, so this one tests something: did anyone look at every line?
        /// <para><b>The escape hatch</b></para>
        /// Set <c>RETROCORE_CONSOLE_CLASSIFY=0</c> for a pure capture run with no verdict. It is
        /// deliberately opt-OUT: a gate you must remember to switch on is a gate that is off.
        /// <para><b>Known bugs do not fail the run</b></para>
        /// They are tracked in BUGS.md and are not new information. But they are named with their
        /// counts in the PASS message too, so even a green run can never read as "clean" while
        /// they are firing.
        /// </remarks>
        /// <summary>
        /// Prints which binaries produced this transcript.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a transcript needs a build stamp</b></para>
        /// On 2026-09-04 three of eight run logs were filed as a defect ("the trap breakdown is
        /// missing") when they had simply been produced by a build that predated the fix which
        /// added it. The logs look alike and sit in one directory; the only thing that separated
        /// them was that a heading's WORDING had changed. That is luck, not a method.
        /// <para>
        /// Two assemblies are stamped, not one. <c>Emulated.HW</c> holds the servicer and the CPU;
        /// a stale copy of it beside a fresh test assembly is the documented way this project gets
        /// a GREEN suite against old code, so the interesting question is not "which build" but
        /// "were these two built together".
        /// </para>
        /// </remarks>
        private static void DumpBuildStamp()
        {
            TestContext.Out.WriteLine("----- BUILD STAMP (check this before comparing two runs) -----");
            WriteAssemblyStamp("Emulated.HW  ", typeof(CpuND500).Assembly);
            WriteAssemblyStamp("Emulated.Tests", typeof(Nd100SintranNd5000OctobusBootHarnessTests).Assembly);
        }

        private static void WriteAssemblyStamp(string label, System.Reflection.Assembly asm)
        {
            string location;
            string built;
            try
            {
                location = asm.Location;
                built = string.IsNullOrEmpty(location)
                    ? "(no file on disk)"
                    : File.GetLastWriteTime(location).ToString("yyyy-MM-dd HH:mm:ss");
            }
            catch (IOException)
            {
                location = "(unreadable)";
                built = "(unreadable)";
            }

            var info = (System.Reflection.AssemblyInformationalVersionAttribute?)
                System.Attribute.GetCustomAttribute(asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute));

            TestContext.Out.WriteLine($"  {label} built {built}  version {info?.InformationalVersion ?? "(none)"}");
            TestContext.Out.WriteLine($"  {new string(' ', label.Length)} {location}");
        }

        /// <summary>
        /// Checks the invariants that hold between numbers this harness already prints.
        /// </summary>
        /// <remarks>
        /// <para><b>What this catches that the line classifier cannot</b></para>
        /// The classifier reads one line at a time, so a pair of individually plausible numbers
        /// that cannot both be right is invisible to it. That is not hypothetical: the page-fault
        /// census printed <c>records posted: 0</c> in every run while the summary beside it read
        /// <c>trapsPosted=151</c>, and it took weeks to notice because nothing compared them.
        /// <para><b>A number with nothing it must agree with cannot be wrong</b></para>
        /// Which is to say it cannot be checked either. Each check below gives one number
        /// something it must agree with; a violation names the BUGS.md entry it belongs to.
        /// Violations are REPORTED, not thrown - several are known-open defects, and failing the
        /// run on them would only teach people to switch the check off.
        /// </remarks>
        /// <summary>
        /// Reports whether the placed DOM program actually ran, as opposed to whether a marker
        /// string turned up on the console.
        /// </summary>
        /// <remarks>
        /// <para><b>Three signals, deliberately not collapsed into one</b></para>
        ///  - <c>MON 0B</c> (ExitFromProgram) posted: the program reached its own exit.
        ///  - final stop mode: <c>WAIT</c> means it is still parked.
        ///  - final <c>PS</c>: 10 is the domain's process segment, 3 is the swapper's. Ending at
        ///    PS=3 means the program never left the swapper at all - NC-A06 spent an hour there
        ///    and was reported as a healthy demand-page walk.
        /// <para>
        /// A single word would hide which of those failed, and they have different causes. The
        /// summary line at the end says RAN only when all three agree.
        /// </para>
        /// </remarks>
        /// <param name="domain">
        /// The domain that was placed and started.
        /// </param>
        /// <param name="stepVerdict">
        /// What <c>Step500</c> returned for the <c>run</c> step, printed beside the real signals
        /// so the gap between the two is visible rather than argued about.
        /// </param>
        /// <summary>
        /// Saves the pack AS SINTRAN LEFT IT to the file named by <c>RETROCORE_ND5000_SAVE_IMAGE</c>.
        /// The pack is mounted from a byte[] (<c>AttachDeviceFile("BD0", img, data)</c>) and the
        /// MEMFS handle makes its own working copy on the first write, so neither the working
        /// image on disk nor the harness's array ever sees a SINTRAN write: corpus709
        /// (2026-09-09) compiled PHELLO with PLANC-500-G00 ("10 LINES COMPILED. 0 DIAGNOSTICS.",
        /// MON 0B) and the working image was byte-identical to the source pack afterwards, the
        /// 1-byte PHELLO:NRF placeholder included. This reads the mounted device back through the
        /// storage manager (the only view that has the writes) so the product of a compile can be
        /// extracted with ndtool. Read while the machine may still be ticking: a block written
        /// during the read can be torn, so use it after the program has exited.
        /// </summary>
        private void SaveMountedPackIfAsked(string tag)
        {
            string? path = Environment.GetEnvironmentVariable("RETROCORE_ND5000_SAVE_IMAGE");
            if (string.IsNullOrWhiteSpace(path) || _machine == null) return;
            try
            {
                var (controllerId, unit) = _machine.ResolveBootDevice("BD0");
                if (controllerId == null)
                {
                    TestContext.Out.WriteLine($"----- save mounted pack ({tag}): BD0 not resolvable -----");
                    return;
                }
                long size = new FileInfo(WorkingImagePath).Length;
                byte[] all = _machine.StorageManager.ReadBlock(controllerId, unit, 0, (int)size);
                File.WriteAllBytes(path, all);
                TestContext.Out.WriteLine($"----- save mounted pack ({tag}): {all.Length} bytes from {controllerId}:{unit} -> {path} -----");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"----- save mounted pack ({tag}) FAILED: {ex.Message} -----");
            }
        }

        /// <returns>
        /// True only when all three signals agree (reached MON 0B, not parked, the domain executed)
        /// - the same condition the VERDICT line prints, so the ladder's OUTCOME line can carry it
        /// instead of a marker index (2026-09-09: run695's cpu-stat printed all nine fields and
        /// posted MON 0B, and the OUTCOME line still said "returned WITHOUT running").
        /// </returns>
        private bool DumpProgramCompletionVerdict(string domain, int stepVerdict)
        {
            var svc = St?.Servicer;
            TestContext.Out.WriteLine($"----- DID `{domain}` ACTUALLY RUN? -----");

            if (svc == null || _att?.Cpu == null)
            {
                TestContext.Out.WriteLine("  (no servicer or CPU - cannot tell"
                    + (_hwAtt?.Cpu != null ? "; microword round: the MON 0B / stop-mode signals are read from the macro CPU handle only" : "") + ")");
                return false;
            }

            int exits;
            svc.MonCallsByNumber.TryGetValue(0, out exits);          // MON 0B ExitFromProgram
            bool exited = exits > 0;
            var stop = _att.Cpu.StopMode;
            bool parked = stop == StopMode.WAIT;
            uint ps = _att.Cpu.regs.PS;
            // PS AT END OF RUN IS A SAMPLE, NOT A STATE - and reading it as a state produced two
            // wrong findings in one day.
            //
            // The machine never stops here: the harness window EXPIRES while it is still
            // executing, and it oscillates between the swapper (PS=3) and the domain (PS=10) all
            // the way through. Two cpu-stat runs ONE MESSAGE apart (run324/run325, same build,
            // identical restarts 53/53 and identical 30B/31B page-in counts) ended PS=3 and PS=10
            // respectively. Nothing differed but the instant of the read.
            //
            // Off that single field I wrote "NC-A06 never left the swapper" (B7) and then a
            // whole entry about run-to-run non-determinism (B23). Both withdrawn. run320's own
            // line said restarts=291/291 with 14/29 user-domain page-ins - a program that never
            // left the swapper cannot post 291 monitor-call restarts.
            //
            // So the DOMAIN-RAN question is answered by counters that ACCUMULATE - user-domain
            // page-ins (MICFU 30B/31B) and monitor-call restarts only happen for a running user
            // domain - and never by an instantaneous register read.
            bool domainRan = svc.MonitorCallRestartsTaken > 0;

            TestContext.Out.WriteLine($"  MON 0B ExitFromProgram posted : {exits}   -> {(exited ? "reached its own exit" : "NEVER EXITED")}");
            TestContext.Out.WriteLine($"  final stop mode               : {stop}   -> {(parked ? "STILL PARKED" : "not parked")}");
            TestContext.Out.WriteLine($"  final PS                      : {ps}   (SAMPLED while still running - {(ps == 3 ? "in the swapper" : "in the domain")} at this instant, NOT a terminal state)");
            TestContext.Out.WriteLine($"  domain ever ran               : {svc.MonitorCallRestartsTaken} monitor-call restarts taken   -> {(domainRan ? "YES - restarts only happen for a running user domain" : "NO")}");
            TestContext.Out.WriteLine($"  Step500 marker verdict        : {(stepVerdict >= 0 ? "OK" : "STALL")}   (a STRING match - not evidence either way)");

            // The MON numbers actually posted, in octal, because that is how SINTRAN names them
            // and a decimal list would have to be converted by every reader.
            var nums = new System.Collections.Generic.List<ushort>(svc.MonCallsByNumber.Keys);
            nums.Sort();
            var sb = new StringBuilder();
            for (int i = 0; i < nums.Count; i++)
                sb.Append(System.Convert.ToString(nums[i], 8)).Append("B:").Append(svc.MonCallsByNumber[nums[i]]).Append(' ');
            TestContext.Out.WriteLine($"  MON calls posted (octal:count): {sb}");

            // "PARKED" IS NOT A FAILURE SIGNAL AFTER THE EXIT (corpus701, 2026-09-09). Once the
            // program has posted MON 0B the ND-5000 has nothing to run and sits in WAIT until
            // SINTRAN hands it the next job - CPU-STAT (all nine fields printed, 39 x 504B, MON 0B)
            // and CAT-CAT5-B06 ("program CAT_COMPILER terminated", MON 0B) both ended stop mode
            // WAIT and were reported "DID NOT COMPLETE" by the first version of this check. The
            // stop mode still tells "never exited" apart into "parked on a read" (LED-FORTRAN at
            // MON 1B) versus "still computing"; it is printed for that, not gated on.
            bool ran = exited && domainRan;
            TestContext.Out.WriteLine(ran
                ? $"  VERDICT: `{domain}` RAN - reached MON 0B and the domain executed" + (parked ? " (idle in WAIT after the exit, as expected)." : ".")
                : $"  VERDICT: `{domain}` DID NOT COMPLETE - " + (!exited ? (parked ? "never reached MON 0B and is parked (waiting for an answer or for input)." : "never reached MON 0B and was still computing when the window closed.") : "MON 0B posted but no monitor-call restart was ever taken.")
                  + " Note the final PS is a sample and proves nothing on its own.");
            return ran;
        }

        /// <param name="at">
        /// Which point in the ladder this reading was taken at. REQUIRED, and not decoration:
        /// see the remarks on when an invariant can and cannot see its own condition.
        /// </param>
        private void DumpInvariantChecks(string at)
        {
            var svc = St?.Servicer;
            TestContext.Out.WriteLine($"----- INVARIANT CHECKS [{at}] (see DETECTION.md section 5) -----");
            if (svc == null)
            {
                TestContext.Out.WriteLine("  (no servicer - nothing to check)");
                return;
            }

            int violations = 0;

            // THE GOAL QUESTION. Seen > Taken means a monitor-call restart was observed but not
            // forwarded to the attached CPU, and a forwarded restart is indistinguishable from a
            // canned answer on SINTRAN's side - it just sends another one. The gap IS the tell.
            violations += Check(
                svc.MonitorCallRestartsSeen == svc.MonitorCallRestartsTaken,
                $"MON restarts Seen({svc.MonitorCallRestartsSeen}) == Taken({svc.MonitorCallRestartsTaken})",
                "a restart was seen but not forwarded - the run does not answer the goal question");

            // B16. Both generations census since 2026-09-04, so this pair is now comparable at all.
            violations += Check(
                svc.TrapStopsPosted == 0 || svc.PageFaultRecordsPosted > 0
                    || svc.LastTrapNumber != 0x26,
                $"trapStops({svc.TrapStopsPosted}) with lastTRAPN=46B implies pageFaultRecords({svc.PageFaultRecordsPosted}) > 0",
                "B16 - the census and the trap poster disagree about whether a page fault happened");

            // B17. Configured vs discovered DIT base. The DIT is where the privileged-instruction
            // gate lives, so a disagreement here is not cosmetic.
            if (_att?.Cpu != null)
            {
                uint ditCfg = _att.Cpu.Registers.DITBASE;
                uint ditObs = svc.ObservedDitBase;
                // DEMOTED TO AN OBSERVATION 2026-09-04 - it was reporting VIOLATED on behaviour
                // the design explicitly allows. `DITBASE` is the base the CPU has CONFIGURED;
                // `ObservedDitBase` is one LEARNED from SINTRAN's trap-config writes, and
                // Nd500CpuProcessBridge adopts the learned one only when the CPU has no base of
                // its own ("a lane that already configured one keeps it"). So they are permitted
                // to differ and my equality check asserted something nobody promised.
                //
                // A check that flags correct behaviour is worse than no check: it teaches the
                // next reader to skip the VIOLATED lines, which is exactly how the page-fault
                // census's confident zero survived for weeks. Printed as an observation until
                // the required relationship is actually known.
                TestContext.Out.WriteLine(ditCfg == ditObs || ditObs == 0
                    ? $"  OBSERVED  DITBASE(0x{ditCfg:X8}) == observed DIT(0x{ditObs:X8})"
                    : $"  OBSERVED  DITBASE(0x{ditCfg:X8}) != observed DIT(0x{ditObs:X8})"
                      + "   -> permitted by design (configured wins over learned); B17 tracks why they converge later");
            }

            TestContext.Out.WriteLine(violations == 0
                ? "  all invariants hold."
                : $"  {violations} INVARIANT VIOLATION(S) above - each names the BUGS.md entry it belongs to.");
        }

        /// <summary>
        /// Reports one invariant and returns 1 when it is violated.
        /// </summary>
        /// <param name="holds">
        /// Whether the invariant held.
        /// </param>
        /// <param name="statement">
        /// The invariant, written with its actual numbers substituted in, so the line is readable
        /// without the reader having to look anything up.
        /// </param>
        /// <param name="meaning">
        /// What a violation means, and which BUGS.md entry it belongs to.
        /// </param>
        /// <returns>
        /// 1 if violated, 0 if it held.
        /// </returns>
        private static int Check(bool holds, string statement, string meaning)
        {
            TestContext.Out.WriteLine(holds
                ? $"  OK        {statement}"
                : $"  VIOLATED  {statement}   -> {meaning}");
            return holds ? 0 : 1;
        }

        private void ClassifyConsoleAndReport()
        {
            DumpBuildStamp();
            DumpInvariantChecks("end of run");

            string tablePath = RetroCore.Testing.TestDataFiles.Require("Nd100", "console-lines.tsv");
            if (!File.Exists(tablePath))
                tablePath = Path.Combine(TestContext.CurrentContext.TestDirectory, "console-lines.tsv");

            Dictionary<string, ConsoleLineRule> rules;
            try
            {
                rules = ConsoleLineClassifier.LoadTable(tablePath);
            }
            catch (InvalidDataException ex)
            {
                // A malformed table is itself a failure worth stopping on - a table nobody can
                // load classifies nothing, which is the state this mechanism exists to prevent.
                Assert.Fail($"console-lines.tsv is malformed: {ex.Message}");
                return;
            }

            var result = ConsoleLineClassifier.Classify(ConsoleText(), rules);
            TestContext.Out.WriteLine();
            TestContext.Out.WriteLine(ConsoleLineClassifier.BuildReport(result, rules));

            string? gate = Environment.GetEnvironmentVariable("RETROCORE_CONSOLE_CLASSIFY");
            bool enforce = !string.Equals(gate, "0", StringComparison.Ordinal);

            var bugSummary = new StringBuilder();
            foreach (var kv in result.BugTotals) bugSummary.Append($" {kv.Key}x{kv.Value}");

            if (enforce && !result.AllLinesClassified)
            {
                int shapes = result.Unclassified.Count;
                var sb = new StringBuilder();
                sb.AppendLine($"{shapes} console line shape(s) have never been classified by anyone.");
                sb.AppendLine("The transcript above is complete - this verdict costs no evidence.");
                sb.AppendLine("Classify each in Emulated.Tests\\ND100\\console-lines.tsv as NORMAL (with a real");
                sb.AppendLine("reason) or BUG:<id> (with an entry in BUGS.md). Do NOT mark one NORMAL to");
                sb.AppendLine("silence it - that is the exact failure this gate replaced.");
                foreach (var kv in result.Unclassified)
                    sb.AppendLine($"  x{kv.Value,-6} {kv.Key}");
                Assert.Fail(sb.ToString());
                return;
            }

            // THE VERDICT GOES TO TestContext.Out AS WELL AS INTO Assert.Pass, AND THAT IS NOT
            // BELT-AND-BRACES - IT IS THE ONLY COPY ANYONE READS.
            //
            // Measured on run322: NUnit does not print an Assert.Pass message in the normal test
            // output. The run's last word was "Passed! - Failed: 0, Passed: 1", with nothing to
            // say that B2, B3 and B15 had all fired in it. A pass message nobody sees is exactly
            // the "clean run" illusion this whole mechanism exists to remove, so the summary is
            // written where it will actually appear.
            if (result.BugTotals.Count > 0)
            {
                TestContext.Out.WriteLine(
                    $"VERDICT: NOT A CLEAN RUN - every console line is classified, but KNOWN BUGS FIRED:{bugSummary} (see BUGS.md)");
                Assert.Pass($"captured - every console line classified, but KNOWN BUGS FIRED:{bugSummary}. "
                    + "This is NOT a clean run. See BUGS.md.");
                return;
            }

            TestContext.Out.WriteLine("VERDICT: clean - every console line classified and no known-bug line fired.");
            Assert.Pass("captured - every console line classified and no known-bug line fired.");
        }

        /// <summary>
        /// THE SAME LADDER, run with the G10 defect deliberately put back
        /// (<c>Diag_SuppressAccpIdleClearOnMicroStart</c>): starting the microprogram no longer
        /// clears <c>_accpIdle</c>, so after SINTRAN's normal 244B TERMINATE every kick is
        /// dropped for the rest of the run - the state the octobus was in before the 2026-07-30
        /// fix.
        ///
        /// WHY THIS TEST EXISTS. The FIXED build never sends 244B at all, so a clean capture
        /// contains zero 244B lines and cannot be cited as evidence about 244B. The ACCP team
        /// asked for the 244B snapshot itself, and the only honest way to produce it is to
        /// reproduce the defect on purpose for one run. The finding this captures is that 244B is
        /// a NORMAL bring-up step, not a timeout: it arrives with a fully-answered command
        /// history behind it.
        ///
        /// It shares the ladder with the normal test rather than copying it - the flow is the
        /// evidence, so a divergent copy would make the two captures incomparable.
        /// </summary>
        [Test]
        public void FullFlow_Octobus_PreG10Fix_Capture244BTerminate()
        {
            // Distinct filenames - must not clobber the good capture.
            _captureTagPrefix = "prefix-g10-defect-";
            Assert.That(St, Is.Not.Null, "the ND-5000 station must exist before arming the diagnostic");
            // USE THE ROUND-AGNOSTIC STATION HANDLE (2026-09-07). This asserted on `St` - which is
            // round-agnostic and non-null on both rounds - and then armed the diagnostic through
            // `_att!.Station!`, which is null BY CONSTRUCTION on the hardware round. The `!`
            // silenced the compiler, not the NRE, so the assertion passed and the very next line
            // threw. EIGHTH instance of the round-specific-handle defect, and the nastiest shape of
            // it: checking one handle and then dereferencing a different one.
            St!.Diag_SuppressAccpIdleClearOnMicroStart = true;
            TestContext.Out.WriteLine("----- DIAG: G10 fix SUPPRESSED for this run (pre-fix reproduction) -----");
            RunFullOctobusLadder();
        }

        /// <summary>
        /// The full octobus ladder: boot, login, @nd-500, status, start-swapper, the read-only
        /// domain phases, then stop-system - capturing at every step. Shared by the normal
        /// capture test and the pre-G10-fix 244B capture so both runs exercise an identical flow.
        /// </summary>
        private void RunFullOctobusLadder()
        {
            // PC WATCH SELECTION. This is the ladder that actually ISSUES start-swapper, so it is
            // the only place a RUNSW watch can measure anything - the short bring-up deliberately
            // never runs the command, and arming the watch there would read zero for a reason that
            // has nothing to do with the machine. Arm BEFORE the boot: RUNSW is reachable from the
            // initial-command chain, not only from the typed command.
            string ladderWatch = Environment.GetEnvironmentVariable("RETROCORE_ND5000_WATCH");
            // THE SAME selector the short bring-up uses (2026-09-07). This was a copy-pasted
            // TWO-arm subset, so twelve of the fourteen named watches could never be armed on the
            // ladder, and asking for one of them armed nothing without saying so. The ladder has
            // no default watch, so an unset variable still arms nothing here, exactly as before.
            TryArmNamedPcWatch(ladderWatch);

            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True, "boot reached 'SINTRAN III RUNNING'");

            // Every step below CAPTURES AND CONTINUES (no mid-flow throw) and the
            // whole flow ALWAYS dumps the transcript, because login-over-octobus is
            // itself part of what we are investigating - a stall must yield a console
            // capture, not a blind assertion failure.
            int enterAt = -1, pwAt = -1, atAt = -1, nd500Entered = -1;
            int statusDone = -1, startDone = -1, listDone = -1, stopped = -1;
            try
            {
                // ~1 s settle, then ESC wakes the login prompt (as a human does).
                RunFor(1000);
                _machine.SerialDataOutput(ESC);

                enterAt = RunUntilAny(ConsoleLength(), 30_000, "ENTER");
                TestContext.Out.WriteLine(Nd5000StateLine($"after ESC (ENTER={(enterAt >= 0 ? "seen" : "STALL")})"));

                if (enterAt >= 0)
                    pwAt = TypeThenExpect("system", 30_000, "PASSWORD");

                if (pwAt >= 0)
                {
                    int atPw = ConsoleLength();
                    Type(""); // CR only, no password on this image
                    atAt = RunUntilAny(atPw, 30_000, "@");
                }

                // ENTER-DIRECTORY for a product floppy mounted by RETROCORE_ND5000_FLOPPY.
                //
                // A domain whose DESCRIPTION-FILE:DESC segment records name a floppy volume -
                // LED-B03's name `(211160B03-XX-01D:FLOPPY-USER)LED-B03` - cannot be placed until
                // that directory is ENTERED, and `place-domain` says exactly that: DIRECTORY NOT
                // ENTERED. Mounting the media is only half the step.
                //
                // FORM THAT WORKS (proven in NllFloppy_EnterDirectory_ListFiles_Capture):
                //     enter-dir,,f-d-1,0
                // The directory name is SKIPPED AS A POSITIONAL so it comes from the floppy's own
                // volume label - media-independent. Answering the interactive "DIRECTORY NAME:"
                // prompt with a bare CR is NOT the same thing: that returns to "@" with no error
                // and enters nothing, and the failure only surfaces later as NO SUCH FILE NAME.
                if (atAt >= 0 && _floppyAttached)
                {
                    int atEd = ConsoleLength();
                    Type("enter-dir,,f-d-1,0");
                    RunUntilAny(atEd, 60_000, "@");
                    TestContext.Out.WriteLine("----- ENTER-DIRECTORY (floppy) transcript -----");
                    TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atEd)));

                    // Print what is actually entered rather than trusting the command's silence.
                    int atLd = ConsoleLength();
                    Type("list-directories-entered,,terminal");
                    RunUntilAny(atLd, 30_000, "@");
                    TestContext.Out.WriteLine("----- LIST-DIRECTORIES-ENTERED -----");
                    TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atLd)));
                }

                // SET-TERMINAL-TYPE before @nd-500, for full-screen ND-500 tools (LED, LED-FORTRAN).
                //
                // WHY THIS EXISTS (2026-09-15): the short bring-up (ShortBringup_..._PlaceAndRun_Capture)
                // issues set-terminal-type from RETROCORE_ND5000_TERM_TYPE, but this FULL ladder did
                // NOT - so a full-ladder LED-B03 run parked at "What is your terminal type?" purely
                // because the type stayed 0 (MON 16B GetTerminalType = 0), NOT because of any octobus
                // terminal-binding limit. SET-TERMINAL-TYPE is a SINTRAN command and must run at the @
                // level BEFORE the tool starts (measured: type 93 = TDV-2200 -> LED reaches "LED:" and
                // exits clean; type 0 -> LED asks its terminal-type question). A bare number targets the
                // caller's own terminal (wrapped as ",,<n>"); pass a value with a comma to target a
                // device explicitly (e.g. "1,93").
                string? ladderTermType = Environment.GetEnvironmentVariable("RETROCORE_ND5000_TERM_TYPE");
                if (atAt >= 0 && !string.IsNullOrEmpty(ladderTermType))
                {
                    string ttArg = ladderTermType.Contains(',') ? ladderTermType : $",,{ladderTermType}";
                    int atTt = ConsoleLength();
                    Type($"set-terminal-type {ttArg}");
                    RunUntilAny(atTt, 60_000, "@");
                    TestContext.Out.WriteLine($"----- SET-TERMINAL-TYPE {ttArg} transcript -----");
                    TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atTt)));
                }

                // @nd-500 -> the ND-500 monitor. Over the octobus this is the key
                // moment: does SINTRAN find the SAMSON CPU at all?
                if (atAt >= 0)
                {
                    // TIMED AND PC-SAMPLED (2026-09-18). With no microcode loaded the monitor prints
                    // "ND-5000 timeout: ACCP was terminated; Microprogram has stopped" before its
                    // prompt. The real ACCP firmware is silent during that wait and the reply shape
                    // does not end it (docs: REAL-ACCP-ND500-MON-STARTUP-HANDSHAKE-2026-09-18), so the
                    // wait is on the SINTRAN side. These two numbers say how long it is in host time
                    // and where the ND-100 sits while it lasts.
                    int atNd500 = ConsoleLength();
                    _hangPcSamples.Clear();
                    var nd500Watch = System.Diagnostics.Stopwatch.StartNew();
                    Type("nd-500");
                    nd500Entered = RunUntilAny(atNd500, 60_000, true, "N500:", "ND-5000:");
                    nd500Watch.Stop();
                    TestContext.Out.WriteLine(
                        $"----- `@nd-500` ({(nd500Entered >= 0 ? "OK" : "STALL")}) "
                        + $"[{nd500Watch.ElapsedMilliseconds / 1000.0:F1}s of {Scaled(60_000) / 1000.0:F0}s window] -----");
                    DumpHangPcHistogram("@nd-500", nd500Entered);

                    // WHAT SINTRAN WROTE INTO SHARED MEMORY DURING THE WAIT. Writes only - the ring
                    // also holds every read, and reads drown the handful of words that matter. If
                    // SINTRAN posts a mailbox message here (a MICFU stamp, an N5STA := MSGN5) that
                    // only a running microprogram could answer, this is where it shows.
                    var nd500Acc = _octobus?.SnapshotMpmAccess();
                    int nd500Writes = 0;
                    if (nd500Acc != null)
                    {
                        for (int i = 0; i < nd500Acc.Count; i++)
                            if (nd500Acc[i].IsWrite) nd500Writes++;
                    }
                    TestContext.Out.WriteLine(
                        $"----- MPM WRITES up to the @nd-500 prompt: {nd500Writes} of {nd500Acc?.Count ?? 0} ring entries "
                        + "(ascending runs of 17+ addresses collapsed to one line; shorter runs in full) -----");
                    if (nd500Acc != null)
                    {
                        // SINTRAN also uses this memory as ordinary RAM, so most writes are bulk
                        // sequential fills (the first version of this dump spent its whole 600-line
                        // cap inside one of them). Collapse those; what is left is the scattered
                        // control words.
                        int n = nd500Acc.Count;

                        // A 256-address page written more than 200 times is a counter or a buffer
                        // (the second version of this dump lost its tail to 2280 writes on page
                        // 0x45D8xx). Such pages are reported as one count line and left out below.
                        var pageWrites = new System.Collections.Generic.Dictionary<uint, int>();
                        for (int p = 0; p < n; p++)
                        {
                            if (!nd500Acc[p].IsWrite) continue;
                            uint page = (uint)nd500Acc[p].Addr >> 8;
                            int c;
                            pageWrites.TryGetValue(page, out c);
                            pageWrites[page] = c + 1;
                        }
                        var pageEnum = pageWrites.GetEnumerator();
                        while (pageEnum.MoveNext())
                        {
                            if (pageEnum.Current.Value > 200)
                                TestContext.Out.WriteLine(
                                    $"  BUSY PAGE 0x{pageEnum.Current.Key:X6}xx: {pageEnum.Current.Value} writes (left out below)");
                        }

                        int i = 0;
                        int printed = 0;
                        while (i < n && printed < 6000)
                        {
                            if (!nd500Acc[i].IsWrite) { i++; continue; }
                            int busy;
                            if (pageWrites.TryGetValue((uint)nd500Acc[i].Addr >> 8, out busy) && busy > 200) { i++; continue; }

                            // Extend the run over following WRITES at address+1 (reads in between
                            // are skipped, they do not break a fill).
                            int runStart = i;
                            int last = i;
                            int runLen = 1;
                            int j = i + 1;
                            while (j < n)
                            {
                                if (!nd500Acc[j].IsWrite) { j++; continue; }
                                if (nd500Acc[j].Addr != nd500Acc[last].Addr + 1) break;
                                last = j;
                                runLen++;
                                j++;
                            }

                            if (runLen > 16)
                            {
                                TestContext.Out.WriteLine(
                                    $"  [{runStart,6}] RUN 0x{nd500Acc[runStart].Addr:X8}..0x{nd500Acc[last].Addr:X8} ({runLen} writes)");
                                printed++;
                            }
                            else
                            {
                                for (int k = runStart; k <= last; k++)
                                {
                                    if (!nd500Acc[k].IsWrite) continue;
                                    TestContext.Out.WriteLine($"  [{k,6}] W 0x{nd500Acc[k].Addr:X8}=0x{nd500Acc[k].Val:X4}");
                                    printed++;
                                }
                            }

                            i = last + 1;
                        }
                    }
                    TestContext.Out.WriteLine(Nd5000StateLine("after @nd-500"));
                }

                if (nd500Entered >= 0)
                {
                    // FIRST ask the monitor what memory configuration it is using: the
                    // ND-500 window base (ADRZERO) is CONFIGURABLE, not hardcoded, and
                    // LIST-MEMORY-CONFIGURATION prints the Local/MPM-5 map incl. the ND-100
                    // page that ND-500 physical address 0 maps to. That page IS where the
                    // octobus shared window (and thus the mailbox) must live - we read it
                    // from the console instead of guessing 0x420000.
                    // Command name is MEMORY-CONFIGURATION (MON60 LIMEM 60B / j04 @014676);
                    // "list-memory-configuration" is not a monitor verb (gives TOO LONG
                    // PARAMETER). It prints the Local/MPM-5 map incl. the ND-100 page that
                    // ND-500 phys addr 0 maps to (= ADRZERO = where our window must live).
                    int atMemCfg = ConsoleLength();
                    Type("memory-configuration");
                    RunUntilAny(atMemCfg, 30_000, "N500:", "ND-5000:");
                    TestContext.Out.WriteLine("----- LIST-MEMORY-CONFIGURATION output -----");
                    TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atMemCfg)));

                    // GIVE THE ND-500 SOME MEMORY. This step was MISSING from the ladder entirely.
                    //
                    // ND-05 documents the bring-up rhythm as
                    //   SET-ND-500-UNAVAILABLE -> DEFINE-MEMORY-CONFIGURATION -> GIVE-ND-500-PAGES
                    //   -> LOAD-CONTROL-STORE -> DEFINE-SWAP-FILE -> LOAD-SWAPPER -> START-SWAPPER
                    // and SINTRAN-Commands.md on GIVE-N500-PAGES says, verbatim: "The specified
                    // number of pages are taken from the ND-100 and released to the ND-500. All
                    // system tables are located in memory belonging to the ND-100. Thus, the
                    // number of pages specified will all be available for USER PROCESSES."
                    //
                    // MEASURED (run425, with three known-count controls passing): FUNCS 052 G5PAG
                    // is never entered in this ladder - hits=0. So the ND-500 had NO pages for
                    // user processes at all, and that matches every symptom of B12:
                    //   - the swapper runs (system tables are in ND-100-owned memory);
                    //   - scalar MON arguments succeed (the microcode puts their VALUES in the
                    //     message, so SINTRAN never touches ND-500 memory);
                    //   - the ONE call that makes SINTRAN dereference a user-process address -
                    //     MON 50B's filename descriptor at ND-500 logical segment 1 - is answered
                    //     153B "illegal address reference in monitor call", and run421 showed
                    //     SINTRAN rejects it WITHOUT issuing any memory read, i.e. on a range
                    //     check rather than a failed fetch.
                    //
                    // Parameter is OCTAL like every SINTRAN numeric. 2000B = 1024 pages; the
                    // configured ND-500 part is 0B-7777B (4096 pages), so this leaves the ND-100
                    // the majority while comfortably covering a domain (LED-FORTRAN-A01 is 636
                    // pages). Overridable with RETROCORE_ND5000_GIVE_PAGES to sweep the value.
                    string givePages = Environment.GetEnvironmentVariable("RETROCORE_ND5000_GIVE_PAGES");
                    if (string.IsNullOrEmpty(givePages)) givePages = "2000";
                    if (givePages != "off")
                    {
                        int atGive = ConsoleLength();
                        Type($"give-n500-pages {givePages}");
                        RunUntilAny(atGive, 60_000, "N500:", "ND-5000:");
                        TestContext.Out.WriteLine($"----- GIVE-N500-PAGES {givePages} output -----");
                        TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Max(0, atGive)));
                    }

                    int atStatus = ConsoleLength();
                    Type("status");
                    // 300s, RAISED from 60s on 2026-07-29 for the same reason as
                    // RunNd500Command (see the note there): `status` LOADS THE CONTROL STORE and
                    // LOADS THE SWAPPER ("> Loading Control Store" / "> Loading Swapper" in the
                    // transcript), so now that those actually do their work it needs more than
                    // 60s of HOST wall-clock. It was being flagged STALL while completing.
                    // This call site is separate from RunNd500Command and was missed when that
                    // one was raised - which is why `status` alone stayed STALL for one run.
                    statusDone = RunUntilAny(atStatus, 300_000, "N500:", "ND-5000:");
                    TestContext.Out.WriteLine(Nd5000StateLine("after status"));

                    // Snapshot the MPM access ring HERE - the STOPMIC/LPARP/VPARP/CPURES
                    // self-consistency loop that yields "Wrong microprogram" runs during
                    // `status`, and the later swapper commands would evict it from the ring.
                    // This capture holds SINTRAN's actual param-cell WRITE (what VPARP must
                    // echo) before CS-staging clobbers it. Also record the VPARP debug line.
                    DumpAccessTrace("after-status");
                    TestContext.Out.WriteLine("----- VPARP debug after status -----");
                    TestContext.Out.WriteLine(St?.LastVparpDebug ?? "(none)");

                    // Capture the bidirectional ACCP exchange right after `status` (the
                    // command that runs the STOPMIC/LPARP/VPARP/CPURES prologue where the
                    // swapper's CPU type/model check fires "Wrong microprogram" = EWRON).
                    // This is the decisive capture: it shows BOTH what the swapper sends AND
                    // exactly what we reply, so any command whose model byte we answer as 0
                    // (default Messack) instead of 0x38 (CS-image word 7) is now visible.
                    DumpAccpExchange("after-status");

                    // GOAL-FIRST ordering (2026-07-19): the CS-load "Wrong microprogram" gate is
                    // now CLEARED (5800 control-store swapped onto the disk), so status downloads
                    // the control store (128 CMWWC blocks over the octobus). The success metric is
                    // the swapper appearing in LIST-ACTIVE-PROCESSES with a real name/magic - run
                    // those commands FIRST, before the crash-prone read-only phase, so the flaky
                    // native runaway (which was truncating the run at list-domain) can't rob us of
                    // the swapper result. LOAD-SWAPPER is INTERACTIVE ("File name:") and leaks the
                    // next command as its filename, so it is dropped - START-SWAPPER starts the
                    // monitor-auto-loaded swapper without a sub-prompt.
                    RunNd500Command("process-status");          // baseline (only SYSTEM idle expected)

                    // ASK THE MONITOR WHAT ITS PHYSICAL-SEGMENT LIMIT ACTUALLY IS (2026-09-07).
                    //
                    // The new blocker after the #17 doorbell fix is `place-domain` answering
                    // NO FREE PHYSICAL SEGMENT (1052B / 554 decimal). Two manuals name ONE cause
                    // for that message, and it is a NUMBER we have never read:
                    //
                    //  - ND-30.049.1 Tuning Guide, section 11, verbatim: "NO-OF-PHYSICAL-SEGMENTS
                    //    is just the maximum number of physical segments that can be used at any
                    //    given time. It must be increased if the error message NO FREE PHYSICAL
                    //    SEGMENT appears." It also names LIST-SYSTEM-PARAMETERS as the way to
                    //    read it.
                    //  - ND-60.136.04A, the error text itself: "The pool of physical segments is
                    //    empty ... The number of physical segments is a system generation
                    //    parameter." And section 8.10.11 gives its ceiling as 2000B = 1024.
                    //
                    // So this prints the one value the documentation says decides the message,
                    // instead of us carving the allocator to guess at it. MON 60B subfunction
                    // 103B RSYSP - answered ND-100-side by SINTRAN's own system monitor, so it
                    // reads REAL SINTRAN data and does not depend on the ND-5000 lane at all.
                    //
                    // Ordering matters: it goes BEFORE start-swapper because the manual
                    // (8.10.11, <max pages fixed>) says GIVE-ND-500-PAGES rewrites the SWAPPER's
                    // copy of these parameters. A second read after place-domain shows the delta.
                    RunNd500Command("list-system-parameters");
                    // DEFINE-SWAP-FILE BEFORE START-SWAPPER (2026-09-06, runs 372/373). This
                    // ladder never defined one, so `place-domain` after START-SWAPPER answered
                    // SWAPPING SPACE NOT AVAILABLE (ENOSWSPACE 1051B, 5P-P2-MON60.NPL:119) and
                    // `run` said NO WELL DEFINED PROGRAM IN MEMORY - a harness gap read as a
                    // machine defect for two runs. The real bring-up rhythm is DEFINE-SWAP-FILE
                    // (046B) -> LOAD-SWAPPER -> START-SWAPPER (nd-500-bus-interface skill, 8.10);
                    // the short bring-up already does this at its own define-swap-file block.
                    {
                        int atDefSw = ConsoleLength();
                        Type("define-swap-file");
                        RunUntilAny(atDefSw, 60_000, "name", "NAME", "N500:", "ND-5000:");
                        Step500("swap-file:data", 120_000, "N500:", "ND-5000:");
                    }
                    startDone = RunNd500Command("start-swapper"); // THE activation - starts the swapper
            // What is ACTUALLY in the physical segment table once the swapper has been started?
            // The swapper faults on its first instruction fetch because segment 1 has no mapping,
            // and the whole question is WHO was supposed to write that entry. This prints the
            // table translation itself reads, so "SINTRAN never filled it" and "we are reading the
            // wrong table" stop being indistinguishable. Pure physical reads - cannot trap.
            // The bound behind "NO FREE PHYSICAL SEGMENT": if this is 0 the workers reject every id.
            // Round-agnostic on purpose - the segment table dump below is macro-only.
            SafeDump("swapper Table-A bound (after start-swapper)",
                () => DumpSwapperTableABound("after start-swapper"));
            SafeDump("swapper phys-seg number bound (after start-swapper)",
                () => DumpSwapperPhysSegBound("after start-swapper"));
            SafeDump("phys-seg free-list bound (after start-swapper)",
                () => DumpPhysSegFreeListBound("after start-swapper"));

            TestContext.Out.WriteLine("----- physical segment table after start-swapper -----");
            // GUARDED (2026-09-07). This was a bare `_att.Cpu.DumpPhysicalSegmentTable(64)`, and
            // `_att` is null BY CONSTRUCTION on the hardware round - so every microword run threw
            // a NullReferenceException HERE, immediately after start-swapper, and lost the entire
            // rest of the ladder: who-is-on, list-active-processes, version, PLACE-DOMAIN and RUN
            // never ran. That is why the microword round "never reached 3START" - nothing ever
            // ASKED it to. The throw did not even fail the run, so the truncation was invisible:
            // the log simply stopped having steps in it.
            //
            // SIXTH instance of the round-specific-handle defect (see the station fix c77ac8cbc,
            // the bridge MON log, the RAM watch, the pcb_pia probe and servicerCpu# above). The
            // previous five blinded a diagnostic; this one silently truncated the measurement.
            if (_att?.Cpu != null)
                TestContext.Out.WriteLine(_att.Cpu.DumpPhysicalSegmentTable(64));
            else
                TestContext.Out.WriteLine(
                    "(n/a on the hw round - DumpPhysicalSegmentTable is a CpuND500 method and the "
                    + "microword round attaches CpuND5000UC)");
            // The context block the start actually read. The state line above is sampled after
            // the CPU has crashed and parked, so it cannot answer "what was in the block"; this
            // can. Block 0 is always dummy (ND-05.017.01 Appendix A.1), so process 0 is at
            // base + 400B.
            uint ctxBase = St?.LoadedContextBlockBase ?? 0;
            if (ctxBase != 0 && _att?.Cpu != null)   // same guard, same reason as the dump above
            {
                TestContext.Out.WriteLine("----- context block after start-swapper -----");
                TestContext.Out.WriteLine(_att.Cpu.DumpContextBlock(ctxBase + 0x100));

            }
            // MICROWORD ROUND TWIN (2026-09-07). The dump above is a CpuND500 method, so the
            // microword round never had a context-block view at all - and its start-swapper
            // failure (swapper answers 2067B EILPHSNO where the macro round answers 0) is exactly
            // a "what did the swapper start with" question. Read the block through the MPM
            // window instead: the block area is ND-500 physical memory, which on the octobus
            // station IS the window (Nd500AddressBase + ctx). Same 25-field layout as
            // DumpContextBlock, plus the live microword P/L/B/R so the two can be compared.
            DumpContextBlockViaWindow("after start-swapper", ctxBase + 0x100);
            // Sample 5MBBANK here, while SINTRAN is still in a normal running state - the
            // resident-mapping anchor is not reliably findable from the end-of-test dump.
            DumpMbBank("after-start-swapper");
            DumpLnewswapCodeWords("after-start-swapper");
                    RunNd500Command("who-is-on");
                    listDone = RunNd500Command("list-active-processes"); // THE success metric
                    RunNd500Command("process-status");          // post-start delta
                    // Crash-survivable capture of the FULL CS-load + swapper exchange (STARTMIC?
                    // 3RMICV? X5ACT activation?) - written now so a later runaway can't lose it.
                    DumpAccpExchange("after-swapper");

                    // Domain-handling read-only phases B-C + F6 (interface-agnostic per
                    // ND500-DOMAIN-HANDLING-TEST-COMMAND-SEQUENCE.md). Lower priority than the
                    // swapper goal and historically where the flaky runaway strikes, so they run
                    // AFTER the swapper capture. D-H (PLACE/RUN/NLL from the 210319H02 floppy)
                    // remain TODO (floppy fixture + full activation).
                    RunNd500Command("version");                 // B1: subsystem/system/swapper/microprogram versions
                    RunNd500Command("list-standard-domains");   // B5: empty on a virgin system
                    RunNd500Command("list-domain");             // C1: virgin user -> DESCRIPTION FILE ERROR (negative control)
                    RunNd500Command("list-table last-n500-msg");// F6: monitor's own 64-msg ring vs our capture

                    // D-H: PLACE + RUN, IN THE RIGHT ORDER AND ONLY NOW.
                    //
                    // Ronny, 2026-08-30: "you need to start-swapper first and then validate with
                    // version and some other commands before testing dom files". Until this block
                    // existed, NEITHER test did that: this ladder starts the swapper and validates
                    // but never places a domain, while ShortBringup_..._NoStartSwapper_... places a
                    // domain having deliberately skipped START-SWAPPER. So the ordinary sequence -
                    // bring the machine up, prove it is alive, THEN ask it to run something - was
                    // the one path never exercised.
                    //
                    // The order matters for what a failure MEANS. place-domain on its own does the
                    // whole bring-up implicitly (control store, swapper, allocation), so when it
                    // fails there is no way to say which of those failed. Reaching it AFTER
                    // start-swapper and after `version` has answered means the machine was proven
                    // alive first, and a failure here is about the DOMAIN, not the bring-up.
                    //
                    // Timeouts match the short bring-up: place-domain is the slowest command on
                    // this lane by a wide margin, and 300s once reported a working sequence as
                    // broken.
                    // The domain comes from RETROCORE_ND5000_DOMAIN like the short bring-up
                    // (run373 was meant to place CAT-CAT5 and placed cpu-stat: it was hardcoded).
                    string ladderDomain = Environment.GetEnvironmentVariable("RETROCORE_ND5000_DOMAIN");
                    if (string.IsNullOrEmpty(ladderDomain)) ladderDomain = "cpu-stat";
                    int ladderPlace = Step500($"place-domain {ladderDomain}", 900_000, "N500:", "ND-5000:");
                    TestContext.Out.WriteLine(Nd5000StateLine("after PLACE-DOMAIN (full ladder)"));
                    // Same bound, read AFTER the failing place-domain: a value that changed between
                    // the two reads means something is clearing it, which is a different defect
                    // from it never being set at all.
                    SafeDump("swapper Table-A bound (after PLACE-DOMAIN)",
                        () => DumpSwapperTableABound("after PLACE-DOMAIN (full ladder)"));
                    SafeDump("swapper phys-seg number bound (after PLACE-DOMAIN)",
                        () => DumpSwapperPhysSegBound("after PLACE-DOMAIN (full ladder)"));
                    SafeDump("phys-seg free-list bound (after PLACE-DOMAIN)",
                        () => DumpPhysSegFreeListBound("after PLACE-DOMAIN (full ladder)"));
                    DumpSwapperHandoverWatch("after PLACE-DOMAIN (full ladder)");
                    DumpPageFaultInstruments("after PLACE-DOMAIN (full ladder)");

                    // THE SECOND READ OF THE PHYSICAL-SEGMENT LIMIT (2026-09-07). Paired with the
                    // one before START-SWAPPER above; see that comment for why this number is the
                    // documented cause of NO FREE PHYSICAL SEGMENT.
                    //
                    // The pair is what makes it a measurement rather than a single number:
                    //  - both reads small (or 0) -> the limit was never configured, and the fix is
                    //    SET-SYSTEM-PARAMETERS (or a pack whose generation set it), not the
                    //    allocator;
                    //  - first read large, second small -> something in the bring-up is CLEARING
                    //    it, which is our defect and a completely different hunt;
                    //  - both large -> the limit is NOT the cause and the allocator's free-slot
                    //    search is, which is the carving job this replaces.
                    // Committed BEFORE the run so the reading cannot be fitted to the result.
                    RunNd500Command("list-system-parameters");

                    // ASK SINTRAN WHAT IT ACTUALLY MAPPED, right after the place and before the
                    // run. These are read-only monitor commands and they answer the B12 question
                    // that no probe on our side can:
                    //
                    //   LIST-ACTIVE-SEGMENTS   "lists all the segments currently in use by a
                    //                           process, the correspondence between LOGICAL and
                    //                           PHYSICAL segments and the name of the process"
                    //   LIST-SEGMENT-TABLE-ENTRY  the physical segment table: name, type, owner,
                    //                           size, attributes and swap-file allocation
                    //
                    // WHY (2026-09-07): LED's failing MON 50B passes a pointer to 0x08001484 -
                    // ND-500 logical SEGMENT 1. Its scalar arguments succeed because the microcode
                    // already placed their VALUES in the message, so SINTRAN never touches ND-500
                    // memory for them; only the descriptor needs a real translation, and that is
                    // the one call answered 153B "illegal address reference in monitor call".
                    // Measured in run421: SINTRAN issues NO memory read at all before rejecting -
                    // it fails a RANGE CHECK, not a fetch. `memory-configuration` reports the
                    // ND-500 space as part 0, width 0B-7777B. So the question is simply whether
                    // logical segment 1 has a physical mapping at the moment of the call, and
                    // these two commands print exactly that.
                    RunNd500Command("list-active-segments all");
                    RunNd500Command("list-segment-table-entry -1");

                    // Marker = the monitor prompt AFTER program exit (the search starts at this
                    // step's console position, so the prompt already on screen cannot match).
                    // "CPU type" - CPU-STAT's own first output line - was removed 2026-09-06:
                    // post-A0 the program finishes in seconds, and an output-line marker ended
                    // the capture MID-PRINT, making the MON 0B completion check report
                    // "NEVER EXITED" for a run that simply had not finished being watched. [B13]
                    // Same per-program input script as the short bring-up (AUTOMAKE/CONVERT need it).
                    string ladderRunInput = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RUN_INPUT");
                    if (!string.IsNullOrEmpty(ladderRunInput))
                        _pendingRunInputLines = ladderRunInput.Split(';');
                    // A one-shot program that prints a COMPLETION line instead of returning to the
                    // monitor prompt (CONVERT-DOM: ">> Finished <<") needs the run step to wait on that
                    // line, not the prompt: the monitor prompt reappears seconds after the command is
                    // typed while the program is still running, ending the step early (measured: an
                    // octobus convert returned in 6.1s with only 71 of ~306 output pages allocated).
                    // RETROCORE_ND5000_RUN_MARKER = ';'-separated markers to wait on instead of the
                    // prompt (e.g. "Finished;NO SUCH PAGE"); RETROCORE_ND5000_RUN_WINDOW_MS overrides
                    // the 900s window. Default behaviour (prompt markers, 900s) is unchanged.
                    string? ladderRunMarker = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RUN_MARKER");
                    int ladderRunWindowMs = 900_000;
                    {
                        string? w = Environment.GetEnvironmentVariable("RETROCORE_ND5000_RUN_WINDOW_MS");
                        if (!string.IsNullOrEmpty(w) && int.TryParse(w, out int pw) && pw > 0) ladderRunWindowMs = pw;
                    }
                    int ladderRun = string.IsNullOrWhiteSpace(ladderRunMarker)
                        ? Step500(RunCommand, ladderRunWindowMs, "N500:", "ND-5000:")
                        : Step500(RunCommand, ladderRunWindowMs, ladderRunMarker.Split(';'));
                    TestContext.Out.WriteLine(Nd5000StateLine("after RUN (full ladder)"));
                    // The probes that matter for B12/NC fire during `run`, not during place-domain:
                    // the domain's MON 50B and MON 503B are made by the PROGRAM. The ladder only
                    // dumped after PLACE-DOMAIN, so every armed probe was read at a point before
                    // the calls it exists to catch. Same class of miss as arming the wrong test.
                    DumpSwapperHandoverWatch("after RUN (full ladder)");
                    // THE RUN VERDICT IS THE COMPLETION CHECK, NOT A MARKER INDEX (2026-09-09). The
                    // old expression keyed on "marker 0 matched" from the days when marker 0 was
                    // "CPU type"; after B13 the markers are the two prompts, so it printed
                    // "returned WITHOUT running" for run695's cpu-stat, which had printed all nine
                    // fields and posted MON 0B to real SINTRAN. Same three signals as the short
                    // bring-up (MON 0B posted, not parked, restarts taken), printed in full above
                    // the OUTCOME line.
                    bool ladderRan = DumpProgramCompletionVerdict(ladderDomain, ladderRun);
                    SaveMountedPackIfAsked("after RUN (full ladder)");
                    TestContext.Out.WriteLine(
                        $"OUTCOME(full ladder): start-swapper={(startDone >= 0 ? "returned" : "STALL")} "
                        + $"place-domain={(ladderPlace >= 0 ? "returned" : "STALL")} "
                        + $"run={(ladderRan ? "RAN (MON 0B posted, domain executed)" : ladderRun >= 0 ? "returned but DID NOT COMPLETE (see the completion check)" : "STALL")}");
                    TestContext.Out.WriteLine(
                        "  NOTE: 'returned' means a prompt came back, NOT that the command worked - "
                        + "read the transcript. Only run=RAN is success.");
                    // SAY IN THE OUTCOME LINE WHETHER A DEFECT WAS INJECTED ON PURPOSE (2026-09-07).
                    //
                    // This ladder is shared by the normal capture and by
                    // FullFlow_Octobus_PreG10Fix_Capture244BTerminate, which deliberately puts the
                    // G10 defect BACK (`Diag_SuppressAccpIdleClearOnMicroStart`) so that every kick
                    // is dropped after SINTRAN's 244B TERMINATE. A run of that test is a
                    // reproduction, not a measurement, and its numbers say nothing about the
                    // machine.
                    //
                    // COST OF NOT HAVING THIS LINE, paid the same day: I ran the pre-G10 test by
                    // mistake, read `msgs=0`, a failed control-store load and three FATAL
                    // timeouts, and started treating them as a regression. The test DOES announce
                    // itself - "DIAG: G10 fix SUPPRESSED" is printed at line 16 of the log - but I
                    // read the middle of a 215,000-line transcript and never saw the top. So the
                    // warning goes where the reader actually looks: on the OUTCOME line, beside the
                    // result it invalidates.
                    bool defectInjected = St?.Diag_SuppressAccpIdleClearOnMicroStart ?? false;
                    TestContext.Out.WriteLine(defectInjected
                        ? "  *** DELIBERATE DEFECT INJECTED (G10 suppressed): this run is a PRE-FIX "
                          + "REPRODUCTION. Its message counts, CS-load result and timeouts are the "
                          + "defect being reproduced and are NOT evidence about the machine. ***"
                        : "  diag: no deliberate defect injected - this is a normal measurement run.");

                    DumpAccpExchange("full-run");

                    int atExit = ConsoleLength();
                    Type("exit");
                    RunUntilAny(atExit, 30_000, "@");
                }

                // Attempt a clean shutdown regardless of how far the flow got.
                //
                // WHY THIS IS NOT A ConsoleText() MATCH (fixed 2026-07-30).
                // It used to wait for "RUN indicator is off" / "CPU stopped" / "WAIT
                // instruction" in the CONSOLE text. Those three strings are not SINTRAN
                // output at all - they are the wording of a Logger.Dbg() line inside our own
                // ND-100 WAIT handler (Instructions.SystemControlInstructions.cs:391), and
                // Logger output never reaches _console (only OnConsoleChar feeds it). So the
                // check could never pass, and stop-system was reported STALL on every run
                // that ever existed. Worse, it is self-defeating by construction: a SUCCESSFUL
                // stop-system halts the ND-100, so the machine deliberately prints NOTHING
                // more. Waiting for console output to prove the console went silent cannot work.
                //
                // The real observable is the CPU's own run state. ST0PSYS (MP-P2-N500.NPL:3759,
                // @147433B) ends with:
                //     "PPWFAIL"; *IRW LV14B DP / LV14; *MST PID / *ION / GO STUPR
                // i.e. it hands over to the power-fail handler on level 14, which stops the
                // processor. Our WAIT handler models that as runState := STATE.OPCOM ("enter
                // OPCOM mode", the front-panel state where RUN is off), so OPCOM/HALT - NOT a
                // console string - is what "stopped cleanly" means here.
                DumpStopSystemMailbox("before-stop-system");
                int atStop = ConsoleLength();
                Type("stop-system");
                stopped = RunUntilStopped(30_000);
                TestContext.Out.WriteLine("----- stop-system console output -----");
                TestContext.Out.WriteLine(ConsoleText().Substring(System.Math.Min(atStop, ConsoleText().Length)));
                DumpStopSystemMailbox("after-stop-system");
            }
            finally
            {
                DumpConsole("octobus-fullflow");

                // Post-mortem, taken HERE deliberately. The ND-5000 runs on its own thread, so
                // a dump placed mid-ladder races it: one run caught the swapper mid-flight with
                // PS still 0 and an empty trace, which reads exactly like "it never ran". The
                // finally block runs last and always, so these describe the end state whatever
                // happened.
                //
                // The trace names the path to the stop, with the base registers each
                // instruction actually used - which is what separates a bad operand address
                // caused by a null base register from a genuinely unmapped segment. The
                // capability tables need PS, which survives the crash.
                // GUARDED (2026-09-07). These were bare `_att.Cpu.Dump...()` calls, and `_att` is
                // NULL BY CONSTRUCTION on the hardware round - so on every microword run this threw
                // an NRE that ended the whole 21-minute ladder, exactly like the sixth instance of
                // this defect. SEVENTH instance of the round-specific-handle mistake: a diagnostic
                // hung off a handle that only one round has, which then destroys the OTHER round's
                // run rather than merely printing nothing.
                TestContext.Out.WriteLine("----- instruction trace (final) -----");
                if (_att?.Cpu != null)
                {
                    TestContext.Out.WriteLine(_att.Cpu.DumpInstructionTrace());
                    TestContext.Out.WriteLine("----- capability tables (final) -----");
                    TestContext.Out.WriteLine(_att.Cpu.DumpCapabilityTables());
                    // RETROCORE_ND5000_DUMPCODE=<hex VA> dumps 8 words of PROGRAM memory there, to
                    // read the exact instruction/operand bytes the emulator executes (the PSEG file
                    // offset does NOT align with the running stream) - used for rung 18's STZ operand
                    // over-read at 0x08001B83. Macro round only (_att.Cpu is CpuND500).
                    string dumpCodeVa = Environment.GetEnvironmentVariable("RETROCORE_ND5000_DUMPCODE");
                    if (!string.IsNullOrWhiteSpace(dumpCodeVa)
                        && uint.TryParse(dumpCodeVa, System.Globalization.NumberStyles.HexNumber, null, out uint dumpCodeAddr))
                    {
                        TestContext.Out.WriteLine($"----- DUMPCODE 8 words at 0x{dumpCodeAddr:X8} (rung 18) -----");
                        try { TestContext.Out.WriteLine(_att.Cpu.DumpVirtualWords(dumpCodeAddr, 8)); }
                        catch (System.Exception ex) { TestContext.Out.WriteLine($"(DUMPCODE failed: {ex.GetType().Name} {ex.Message})"); }
                    }
                }
                else
                {
                    TestContext.Out.WriteLine(
                        "(n/a on the hw round - DumpInstructionTrace/DumpCapabilityTables are CpuND500 "
                        + "methods and `_att` is null here; the microword round's equivalent is the "
                        + "MicroStateTrace)");
                }

                // The swapper parks in WAIT on a MONITOR CALL to the ND-100 (segment 31 is the
                // indirect "other machine" capability). Parked is the correct resting state for
                // a swapper with nothing to do - but "waiting for an answer that never came"
                // looks identical from outside. This log is what tells them apart: it records
                // each call the swapper made, its parameters, and what SINTRAN wrote back.
                TestContext.Out.WriteLine("----- swapper physical list (snapshot while context live) -----");
                TestContext.Out.WriteLine(_swapperListSnapshot ?? "(never captured - PS was 0 at every sample point)");

                // WHY THE SWAPPER DIED. The second MON 377B carries selector 0o2047 = SWPFA
                // (SWPFATAL), and the swapper-k01 disassembly shows the caller: the routine at
                // 1000107011 walks a list in PHYSICAL memory (under DMOF), counts elements whose
                // halfword at +8 is 1, and reports internal code 0o201 when it counts NONE.
                //   1000107017  w2 := $1000461024   ; head pointer, read from DSEG 0x08026214
                //   1000107143  dmof                ; physical addressing from here
                //   1000107145  h2 := r2.(10)       ; the +8 halfword it tests against 1
                //   1000107200  w1 := r.4           ; link to next element
                // So: dump that head word, then walk the list it points at. An empty/garbage
                // head and a populated list whose +8 is never 1 are different bugs, and the
                // fatal code alone cannot tell them apart.
                // NINTH instance, and the reason a sweep was worth doing (2026-09-07): the `?` here
                // is on `Bridge`, not on `_att`, so this throws on the hardware round just like the
                // dumps above. Fixing only the first site would have moved the SAME NRE eight lines
                // down and cost another 21-minute run to rediscover.
                var monLog = _att?.Bridge?.MonCallLog;
                TestContext.Out.WriteLine($"----- swapper MON call log ({monLog?.Count ?? 0}) -----");
                if (monLog != null)
                    for (int mi = 0; mi < monLog.Count; mi++)
                        TestContext.Out.WriteLine(monLog[mi]);
            }

            TestContext.Out.WriteLine($"OUTCOME: ENTER={(enterAt >= 0 ? "OK" : "STALL")} "
                + $"login={(atAt >= 0 ? "OK" : "STALL")} "
                + $"nd-500={(nd500Entered >= 0 ? "OK" : "STALL")} "
                + $"status={(statusDone >= 0 ? "OK" : "STALL")} "
                // start-swapper reports what the SWAPPER did, not what the PROMPT did.
                //
                // It used to print OK whenever the command returned, and that read green through
                // every run in which the swapper never started at all: measured 2026-08-27 on a
                // pack with the correct microcode, "start-swapper=OK" alongside startSeen=0,
                // startTaken=False, startMicfu=0B and zero occurrences of "Allocating memory".
                // A single self-reported OK with no denominator can be believed but never
                // checked. StartSeen is the checkable one - the servicer counts the 3START MICFU
                // it actually processed - so print BOTH: prompt-returned AND started.
                + $"start-swapper=[prompt={(startDone >= 0 ? "OK" : "STALL")} "
                + $"started={(St?.Servicer?.StartMessagesSeen ?? 0)}] "
                + $"list={(listDone >= 0 ? "OK" : "STALL")} "
                + $"stop-system={(stopped >= 0 ? "OK" : "STALL")}");

            // Diagnostic capture: the flow ALWAYS yields a transcript. We do NOT
            // hard-fail on the login / ND-500-over-octobus outcomes (that is exactly
            // what we are investigating). The only invariant is that the machine
            // booted (asserted above); everything else is captured for analysis.
            Assert.Pass("captured - see the transcript + OUTCOME line for the ND-500-over-octobus result");
        }

        /// <summary>
        /// Type one ND-500/5000 monitor command, wait for the next prompt (N500:/ND-5000:),
        /// and echo the command's console slice + the ND-5000 state line to the test output
        /// so each command's result is individually evaluable. Returns the RunUntilAny index
        /// (>=0 = a prompt came back, -1 = STALL).
        /// </summary>
        private int RunNd500Command(string cmd)
        {
            // Crash breadcrumb: a runaway can crash the TEST HOST natively, bypassing the
            // finally/DumpConsole. Append the command boundary to a file BEFORE and AFTER so
            // a post-mortem shows exactly which monitor command was in flight when it died.
            Breadcrumb($">> BEGIN {cmd}");
            int at = ConsoleLength();
            _currentCmdLabel = cmd;
            Type(cmd);
            // 300s, RAISED from 60s on 2026-07-29. Not padding: with the RIOM defects fixed the
            // swapper actually DOES ITS WORK (`start-swapper` really loads it and it allocates
            // 7110B pages), and that legitimately takes longer than 60s of HOST wall-clock.
            //
            // At 60s the prompt still arrived - just after the deadline - so the harness flagged
            // `status` and `start-swapper` as STALL while the commands were in fact completing,
            // and the next command then ran fine against the returned prompt. Proven by re-running
            // with RETROCORE_HARNESS_TIMEOUT_SCALE=5: both became OK with no code change.
            //
            // This matters beyond the flag. Every timeout here is HOST wall-clock, so a STALL
            // conflates "never happened" with "not within N host seconds" - and a false STALL is
            // exactly the kind of evidence that sends an investigation after phantom root causes.
            // Prefer a generous ceiling; a genuinely hung command still fails, just later.
            _hangPcSamples.Clear();
            _hangNd5000PcSamples.Clear();   // A2: reset with the ND-100 histogram, same window
            _hangNd5000StopModes.Clear();
            _worstPumpMs = 0;

            // RONNY'S RULE 2026-08-30: "never ever wait more than 5 minutes for the swapper to
            // start." START-SWAPPER gets a HARD 300 s cap that is NOT multiplied by
            // RETROCORE_HARNESS_TIMEOUT_SCALE - a scale factor is for measuring "slow vs dead" on
            // commands that DO complete, and this one never has. Everything else keeps the scaled
            // window.
            //
            // NOTE the cap alone is not sufficient and must not be trusted on its own: the wait
            // loop only tests the deadline BETWEEN Pump() calls, so a Pump that blocks defeats any
            // timeout. That is why Pump is now timed and why _worstPumpMs is reported below.
            bool isStartSwapper = cmd.Trim().StartsWith("start-swapper", StringComparison.OrdinalIgnoreCase);

            // ANCHOR THE SEARCH AFTER THE ECHOED COMMAND, or a prompt that was already on the way
            // counts as the command completing. MEASURED FALSE POSITIVE 2026-08-30: start-swapper
            // reported promptReturned=True with a console slice of exactly
            //     (newline) ND-5000: start-swapper
            // i.e. the previous command's prompt plus this command's echo, and NO output at all.
            // The marker matched text that did not come from running the command. Same class as
            // `place-domain=returned` - a control-flow signal read as a result.
            //
            // Wait briefly for the echo, then search only PAST it. If the echo never appears the
            // offset is left alone, which is the conservative choice: it can only make the wait
            // longer, never make a false completion easier.
            int searchFrom = at;
            {
                var echoSw = System.Diagnostics.Stopwatch.StartNew();
                while (echoSw.ElapsedMilliseconds < 5_000)
                {
                    Pump();
                    string t = ConsoleText();
                    int idx = t.IndexOf(cmd, System.Math.Max(0, at), StringComparison.Ordinal);
                    if (idx >= 0) { searchFrom = idx + cmd.Length; break; }
                    Thread.Sleep(1);
                }
            }

            int done = isStartSwapper
                ? RunUntilAnyUnscaled(searchFrom, 300_000, "N500:", "ND-5000:")
                : RunUntilAny(searchFrom, 300_000, true, "N500:", "ND-5000:");

            // VALIDATE THAT THE SWAPPER ACTUALLY STARTED, and log everything needed to find out why
            // it did not. A returned prompt is NOT proof it started - the harness's own history has
            // "returned" meaning "failed faster" more than once.
            if (isStartSwapper)
            {
                DumpStartSwapperEvidence(done >= 0, slice: ConsoleText().Substring(System.Math.Max(0, at)));
            }
            string slice = ConsoleText().Substring(System.Math.Max(0, at));
            // Persist each command's full output as it completes, so a later command's
            // native crash (e.g. load-swapper) does NOT lose the earlier commands' results.
            Breadcrumb($"<< END   {cmd} ({(done >= 0 ? "OK" : "STALL")})\n----- @nd-500 `{cmd}` -----\n{slice}");
            TestContext.Out.WriteLine($"----- @nd-500 `{cmd}` ({(done >= 0 ? "OK" : "STALL")}) -----");
            TestContext.Out.WriteLine(slice);
            TestContext.Out.WriteLine(Nd5000StateLine($"after {cmd}"));

            // Shared with Step500 - one histogram dump, not two. [no-copy rule]
            DumpHangPcHistogram(cmd, done);

            return done;
        }

        /// <summary>
        /// Validate that START-SWAPPER actually started the swapper, and dump everything needed to
        /// find out why it did not.
        /// </summary>
        /// <remarks>
        /// START-SWAPPER is MON 60B subfunction 054B RUNSW and a MANDATORY rung of the bring-up
        /// ladder. It has never once been observed to complete on this lane, and every earlier
        /// measurement used the NoStartSwapper test variant, which skips it.
        ///
        /// A RETURNED PROMPT IS NOT PROOF THE SWAPPER STARTED. This harness has already been
        /// fooled once by exactly that: `place-domain=returned` was an ERROR path that returned
        /// faster because it failed earlier. So this checks the machine, not the prompt.
        /// </remarks>
        private void DumpStartSwapperEvidence(bool promptReturned, string slice)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"===== START-SWAPPER EVIDENCE (promptReturned={promptReturned}) =====");

            // 1. THE DEADLINE ITSELF. A cap that could not be evaluated is not a cap - report the
            //    worst single Pump so "hung inside one Run call" is distinguishable from "the
            //    guest looped while Run kept returning". These need different fixes.
            sb.AppendLine($"worst single Pump(): {_worstPumpMs} ms, entered at "
                + $"PC={Numeric.Num2Str(_worstPumpPc)} pil={_worstPumpPil}");
            sb.AppendLine(_worstPumpMs > 10_000
                ? "  *** A SINGLE Run() CALL BLOCKED. The wait loop only tests its deadline BETWEEN"
                  + " Pump calls, so NO timeout can fire while this is happening. Fix this first. ***"
                : "  (no single Run call blocked - the deadline was evaluable, so the guest itself"
                  + " did not produce the marker)");

            // 2. DID THE SWAPPER ACTUALLY START? The swapper is ND-500 process 0; if it is running
            //    the CPU is out of its parked state. State, not prompt.
            sb.AppendLine(Nd5000StateLine("at START-SWAPPER verdict"));

            // 3. WHAT SINTRAN ASKED THE ND-500 TO DO. RUNSW should put a message on the mailbox;
            //    if the servicer saw no MICFU at all then nothing was ever asked, which is a
            //    different bug from "asked and got no answer".
            var srv = St?.Servicer;
            if (srv != null)
            {
                sb.AppendLine($"servicer: {srv.DeclineTotals()}");
            }


            // 5. WHERE THE ND-100 WAS. Octal, because SINTRAN listings are octal and this is meant
            //    to be resolved against one. The distribution matters more than any single sample:
            //    ONE hot PC is a spin, a SPREAD is progress that never reached the marker.
            if (_hangPcSamples.Count > 0)
            {
                var keys = new System.Collections.Generic.List<uint>(_hangPcSamples.Keys);
                keys.Sort((a, b) => _hangPcSamples[b].CompareTo(_hangPcSamples[a]));
                int total = 0;
                for (int i = 0; i < keys.Count; i++) total += _hangPcSamples[keys[i]];
                sb.AppendLine($"ND-100 PC during start-swapper: {total} samples, {keys.Count} distinct (PC,PIL)");
                for (int i = 0; i < keys.Count && i < 20; i++)
                    sb.AppendLine($"    PC={Numeric.Num2Str((ushort)(keys[i] & 0xFFFF))} pil={keys[i] >> 16}"
                        + $"  x{_hangPcSamples[keys[i]]}"
                        + (i == 0 && keys.Count == 1 ? "   <<< SINGLE PC = A SPIN" : ""));
            }
            else
            {
                sb.AppendLine("ND-100 PC during start-swapper: NO SAMPLES - the sampler never ran,"
                    + " so its silence says nothing about the machine.");
            }

            sb.AppendLine("----- console slice -----");
            sb.AppendLine(slice);
            TestContext.Out.WriteLine(sb.ToString());
            Breadcrumb(sb.ToString());

            // 4. THE SWAPPER HAND-OVER SITES - whether 5ACTSWAPPER was reached at all. This one
            //    prints itself rather than returning a string, so it goes out separately.
            DumpSwapperHandoverWatch("start-swapper verdict");
            try
            {
                string dir = Path.GetDirectoryName(WorkingImagePath)!;
                File.WriteAllText(Path.Combine(dir, "sintran-octobus-start-swapper-evidence.txt"), sb.ToString());
            }
            catch { /* diagnostics must never mask the real failure */ }
        }

        /// <summary>
        /// Write the current MPM access ring to a tagged file NOW (mid-flow), so a snapshot
        /// survives later eviction / a downstream crash. Also summarizes writes to the low
        /// param region [base, base+0x1000) - where the VPARP self-consistency test word lives.
        /// </summary>
        /// <summary>
        /// Dump the guest's OWN code words around both candidate addresses for
        /// <c>LNEWSWAP</c>, so the instruction that zeroes <c>SWPINFO</c> is named from the bytes
        /// that actually execute rather than from the NPL listing.
        /// </summary>
        /// <param name="tag">
        /// Label for this dump in the transcript.
        /// </param>
        /// <remarks>
        /// <para><b>Why bytes and not the listing</b></para>
        /// Three separate reasoning routes to this line have each needed a correction: the listing
        /// address was used without the <c>+0o200</c> MP-P2-N500 relocation for eleven rounds; the
        /// aliasing verdict built on it was withdrawn; and the writes log's <c>pc=</c> field cannot
        /// name a writer, which our own <c>NDBusOctobus.Nd100WriteContext</c> comment documents
        /// after a previous session measured a READ instruction heading a write log.
        ///
        /// <para><b>What this settles</b></para>
        /// The cell at ND-100 physical <c>0x428DB8</c> is written <c>00 00 8E 30</c> by SINTRAN and
        /// then zeroed, all four bytes, twice, each time immediately before <c>LNEWSWAP</c>'s first
        /// gate reads zero and parks the swapper. The thread tag says the ND-100 instruction loop
        /// does the zeroing; which instruction is open. Dumping both windows also tests the
        /// <c>+0o200</c> mapping for this specific line - whichever window carries a recognisable
        /// <c>LNEWSWAP</c> prologue is the real one.
        ///
        /// <para><b>Read it as raw words</b></para>
        /// No disassembly is attempted here on purpose. A wrong decode printed as a mnemonic reads
        /// as fact; raw octal forces the decode to happen deliberately, against the manual.
        /// </remarks>
        private void DumpLnewswapCodeWords(string tag)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"----- LNEWSWAP code words ({tag}) - raw guest memory, no decode -----");
            // Both candidates: the listing address, and the listing address + 0o200.
            uint[] bases = { 0xBB38, 0xBBB8 };   // 0o135470 and 0o135670
            foreach (uint b in bases)
            {
                sb.Append($"\n  window at {Numeric.Num2Str((ushort)b)} "
                          + (b == 0xBBB8 ? "(listing + 0o200, the linked candidate)" : "(raw listing address)"));
                for (uint w = b; w <= b + 10; w++)
                {
                    ushort v;
                    try { v = _machine.mem.ReadMemory32W(w << 1, false); }
                    catch { v = 0xDEAD; }
                    sb.Append($"\n    {Numeric.Num2Str((ushort)w)}  {Numeric.Num2Str(v)}");
                }
            }
            TestContext.Out.WriteLine(sb.ToString());
        }

        private void DumpAccessTrace(string tag)
        {
            // Cheap: dump only the never-evicted low param-region log (small), NOT a 262K-tuple
            // full-ring snapshot mid-flow (that heavy copy/string-build aggravated the flaky
            // crash and hid this capture). Written immediately to a file so it survives a crash.
            var plog = _octobus?.SnapshotParamLog();
            if (plog == null)
                return;
            var paramRegion = new StringBuilder();
            for (int i = 0; i < plog.Count; i++)
                paramRegion.AppendLine($"  {(plog[i].IsWrite ? 'W' : 'R')} 0x{plog[i].Addr:X8}=0x{plog[i].Val:X4}");
            try
            {
                string dir = Path.GetDirectoryName(WorkingImagePath)!;
                File.WriteAllText(Path.Combine(dir, $"sintran-octobus-param-region-{tag}.txt"), paramRegion.ToString());
            }
            catch { /* diagnostics must never mask the real failure */ }
            // Also drop it into the crash-survivable breadcrumb so it is never lost.
            Breadcrumb($"----- param-region [{tag}] [0x{MpmStart:X8},+0x1000) -----\n{paramRegion}");
        }

        /// <summary>
        /// Dump the BIDIRECTIONAL ACCP exchange trace (both ND-100-&gt;station commands AND our
        /// Messack/Messnak/VPARP replies) to a tagged file. This is the capture that was
        /// missing all along: the old frame trace logged only ND-100-&gt;station frames, so we
        /// could never see which command carries the CPU type/model byte that the swapper's
        /// CS-load compares against the control-store image word 7 (the "Wrong microprogram"
        /// = EWRON gate, J04 monitor carve 2026-07-19). Any command decoded as UNKNOWN(...)
        /// in this dump is a prime suspect for that model read.
        /// </summary>
        private void DumpAccpExchange(string tag)
        {
            var log = St?.SnapshotAccpExchangeLog();
            if (log == null)
                return;
            var sb = new StringBuilder();
            for (int i = 0; i < log.Length; i++)
                sb.AppendLine(log[i]);

            // Put the 244B snapshot IN THE FILE, not only in the NUnit console. The file is what
            // gets handed to the ACCP team, and the whole point of the snapshot is that it shows
            // the command history behind a 244B - which is unreadable if the two live apart.
            var st244 = St;
            if (st244 != null)
            {
                sb.AppendLine();
                sb.AppendLine($"# commands={st244.AccpCommandLog.Count} unanswered={st244.AccpUnansweredCount} accpIdle={st244.AccpIdle}");
                sb.AppendLine(string.IsNullOrEmpty(st244.AccpLogAt244B)
                    ? "# 244B TERMINATE: never seen in this run"
                    : "# 244B TERMINATE snapshot: " + st244.AccpLogAt244B);
            }
            try
            {
                string dir = Path.GetDirectoryName(WorkingImagePath)!;
                File.WriteAllText(Path.Combine(dir, $"sintran-octobus-accp-exchange-{_captureTagPrefix}{tag}.txt"), sb.ToString());
            }
            catch { /* diagnostics must never mask the real failure */ }

            // DIAG: the instruction-level trace armed at the first CMRWC/DUCS read-back. Written to
            // its own file (it is far too large for the NUnit console) so the JRWCS checksum window
            // can be read instruction-by-instruction against the carved 030-S3SM5.asm.
            try
            {
                var il = RetroCore.CPU.ND100.CpuND100.DiagInstrLog;
                if (il.Count > 0)
                {
                    var isb = new StringBuilder();
                    for (int i = 0; i < il.Count; i++)
                        isb.AppendLine(il[i]);
                    string dir2 = Path.GetDirectoryName(WorkingImagePath)!;
                    File.WriteAllText(Path.Combine(dir2, $"sintran-octobus-instr-trace-{tag}.txt"), isb.ToString());
                    TestContext.Out.WriteLine($"----- instruction trace ({tag}): {il.Count} instructions written to sintran-octobus-instr-trace-{tag}.txt -----");
                }
            }
            catch { /* diagnostics must never mask the real failure */ }

            TestContext.Out.WriteLine($"----- ACCP bidirectional exchange trace ({tag}) [{log.Length} msgs] -----");
            TestContext.Out.WriteLine(sb.Length == 0 ? "(no ACCP OMD-3 exchanges recorded)" : sb.ToString());
        }

        /// <summary>Set once the breadcrumb has been rolled, so it happens ONCE PER PROCESS.</summary>
        /// <remarks>
        /// NOT once per test. [SetUp] runs before each of this fixture's 10 tests, so rolling there
        /// unconditionally would keep only the LAST test's breadcrumb plus one, and throw the other
        /// eight away - which is the same "the diagnostic destroyed itself" failure this roll exists
        /// to fix, just faster. One roll per process means a whole-fixture run lands in ONE file
        /// covering all its tests, and the next run of the fixture starts clean.
        /// The fixture is [NonParallelizable], so a plain static needs no interlock.
        /// </remarks>
        private static bool s_breadcrumbRolled;

        /// <summary>
        /// Start each RUN's breadcrumb fresh, keeping exactly ONE previous generation.
        ///
        /// WHY (measured 2026-08-28): Breadcrumb() below is deliberately APPEND-only, because its
        /// whole job is to survive a crash that kills the host before DumpConsole can run. But
        /// nothing ever reset it, so every run of this harness since 2026-07-19 appended to the
        /// same file and it reached 741 MB. That does not just waste disk - it destroys the
        /// diagnostic. The point of a breadcrumb is to read the last few lines and see where THIS
        /// run stopped, and in a 741 MB file accumulated over five weeks there is no way to tell
        /// this run's entries from any other run's. Measured the hard way: tailing it during a live
        /// run returned a capture from the previous day.
        ///
        /// Rolling to ".prev" rather than deleting keeps the append-only guarantee intact where it
        /// actually matters: if a run dies, its breadcrumb survives until the NEXT run starts, and
        /// even then it survives one more generation. A rename is atomic and costs nothing on the
        /// same volume, so this stays cheap however large the file got.
        /// </summary>
        private void RollBreadcrumb()
        {
            if (s_breadcrumbRolled) return;
            s_breadcrumbRolled = true;
            try
            {
                string dir = Path.GetDirectoryName(WorkingImagePath)!;
                string cur = Path.Combine(dir, "octobus-breadcrumb.txt");
                if (!File.Exists(cur)) return;
                string prev = Path.Combine(dir, "octobus-breadcrumb.prev.txt");
                if (File.Exists(prev)) File.Delete(prev);
                File.Move(cur, prev);
            }
            catch { /* diagnostics must never mask the real failure */ }
        }

        /// <summary>
        /// Append a crash-survivable breadcrumb line to a file in the working dir.
        /// Reset once per run by RollBreadcrumb() above - do NOT change this to truncate here,
        /// the append is what makes it survive a host crash mid-run.
        /// </summary>
        private void Breadcrumb(string msg)
        {
            try
            {
                string dir = Path.GetDirectoryName(WorkingImagePath)!;
                File.AppendAllText(Path.Combine(dir, "octobus-breadcrumb.txt"), msg + Environment.NewLine);
            }
            catch { /* diagnostics must never mask the real failure */ }
        }

        private void DumpConsole(string tag)
        {
            string text = ConsoleText();
            string frames = FramesText();

            // Console position of "@nd-500" so the frame trace (which stamps cpos) can
            // be correlated with the CPU-presence probe moment.
            int nd500Pos = text.IndexOf("@nd-500", StringComparison.Ordinal);

            TestContext.Out.WriteLine($"----- captured console ({tag}) -----");
            TestContext.Out.WriteLine(text);
            TestContext.Out.WriteLine($"----- octobus frame trace ({tag}) [@nd-500 at cpos {nd500Pos}] -----");
            TestContext.Out.WriteLine(frames.Length == 0 ? "(NO frames received by the ND-5000 station during the whole run)" : frames);
            TestContext.Out.WriteLine($"----- VPARP scaling debug ({tag}) -----");
            TestContext.Out.WriteLine(St?.LastVparpDebug is { Length: > 0 } vd ? vd : "(no VPARP seen)");
            var svc = St?.Servicer;
            TestContext.Out.WriteLine($"----- servicer MICFU trace ({tag}) [MicroVersion=0x{svc?.MicroVersion:X4} CpuParameter=0x{svc?.CpuParameter:X4}] -----");
            string sm = ServicerMsgsText();
            TestContext.Out.WriteLine(sm.Length == 0 ? "(NO mailbox MICFU processed - the mailbox was never walked over the octobus)" : sm);

            // THE ORDER-FAITHFUL LOG. Read THIS one for sequence questions; the trace above is
            // served-path only and silently omits 3START/3MONCO [standoff section 160].
            TestContext.Out.WriteLine($"----- servicer MICFU arrival order, ALL messages ({tag}) -----");
            string sa = ServicerAllMsgsText();
            TestContext.Out.WriteLine(sa.Length == 0 ? "(no messages observed)" : sa);

            // EVERY NODE THE CHAIN WALK VISITED, served or not.
            //
            // The MICFU trace above lists only what was SERVED, so a node the walk saw and
            // skipped is invisible in it - and that is exactly the ambiguity blocking the
            // "> Loading Swapper" stall. A separate queue walk reports a node carrying
            // MICFU=0o23 (3START) that the MICFU trace never mentions. Either the walk visited it
            // and declined it, which is a servicer defect, or it was never in the chain, which is
            // a linking defect - opposite fixes, and no dump produced so far could tell them
            // apart. This one names it per node.
            TestContext.Out.WriteLine($"----- mailbox chain walk ({tag}) -----");
            TestContext.Out.WriteLine(svc?.ChainWalkReport() ?? "(no servicer)");

            // WHO ANSWERED THE MONITOR CALLS ON THIS LANE. The bridge has carried MonPathReport()
            // all along and NO octobus capture has ever printed it - the classic harness prints
            // its equivalent, this one did not. So the octobus lane has produced console output
            // for weeks with no record of which layer produced it, which is exactly the situation
            // that made "are we running simulated MON calls?" unanswerable on 2026-08-24.
            TestContext.Out.WriteLine($"----- MON path ({tag}) -----");
            TestContext.Out.WriteLine(LiveMonPathReport());

            // WHO ANSWERED THE MONITOR CALLS - the project's whole point, as a pair of numbers.
            //
            // 3MONCO (24B) and 3WMONCO (26B) FORWARD to the attached CPU when the ProcessHost
            // accepts the restart, and fall back to a canned answer when it does not. The two are
            // INDISTINGUISHABLE from SINTRAN's side - it simply sends another one either way - so
            // no console transcript can tell a forwarded run from a faked one. The pair can:
            // Seen counts every restart offered, Taken counts those the CPU actually took, and
            // Seen > Taken IS the gap. A single number here could only be believed.
            // AND THE PAIR NEEDED A THIRD NUMBER (2026-08-29). Seen/Taken starts counting at the
            // OFFER, so it is blind to a stop that never got one: the octobus short bring-up posted
            // TWO MON 377B stops (swpfu[LNEWSWAP:2]) against seen=1 taken=1, and this line printed
            // "no gap" - which is true of what it measures and reads as healthy when the swapper is
            // sitting on an unanswered call. POSTED -> OFFERED -> TAKEN separates the two failures.
            TestContext.Out.WriteLine(
                $"----- MON restart path ({tag}) ----- posted={svc?.MonitorCallStopsPosted} "
                + $"(recordOnly/microcodeExit={svc?.MonitorCallStopsLeftToMicrocode}) "
                + $"seen={svc?.MonitorCallRestartsSeen} "
                + $"taken={svc?.MonitorCallRestartsTaken} "
                + $"activationsLeftToMicrocode={svc?.ActivationsLeftToMicrocode}"
                + (svc != null && svc.MonitorCallStopsPosted > svc.MonitorCallRestartsSeen
                    ? $"  <- {svc.MonitorCallStopsPosted - svc.MonitorCallRestartsSeen} stop(s) "
                      + "posted with no restart yet: that many processes are currently parked on a "
                      + "monitor call. THIS IS A STATE, NOT A VERDICT - for the SWAPPER it is the "
                      + "designed idle: LNEWSWAP with nothing to do answers the served node, marks "
                      + "SWMSG PSWWAIT (free) and returns to the message loop WITHOUT restarting "
                      + "the swapper, which is woken later by 5ACTSWAPPER when work arrives "
                      + "(MP-P2-N500.NPL:135470 and SWPD4 at 135747). Check WHICH process is "
                      + "parked and whether it should have had work before calling this a fault."
                    : "")
                + (svc != null && svc.MonitorCallRestartsSeen > svc.MonitorCallRestartsTaken
                    ? $"  <- GAP of {svc.MonitorCallRestartsSeen - svc.MonitorCallRestartsTaken}: "
                      + "that many restarts were answered by US, not forwarded to the CPU"
                    : "")
                + (svc != null
                    && svc.MonitorCallStopsPosted == svc.MonitorCallRestartsSeen
                    && svc.MonitorCallRestartsSeen == svc.MonitorCallRestartsTaken
                    ? "  (no gap on either side - every stop got a restart and the CPU took it)"
                    : ""));

            // THE LEDGER ON BOTH ROUNDS (2026-09-09, lesson #43 again). Until now the MON-ANSWER
            // LEDGER (which message each stop was written into, its N5STA at that moment, the
            // argument values and addresses) was printed only by the short bring-up test, so the
            // full ladder on the microword round had no record of WHERE a stop went - run672's
            // "did the swapper's twelfth 377B land on 0x8D30 or on CPU-STAT's 0x8E30" had to be
            // inferred from dumps. The list is capped at 200 entries by the servicer.
            if (svc != null)
            {
                var ledger = svc.MonAnswerLog;
                TestContext.Out.WriteLine($"----- MON-ANSWER LEDGER ({tag}) (call, argc, target message, N5STA at the write): {ledger.Count} -----");
                for (int li = 0; li < ledger.Count; li++) TestContext.Out.WriteLine("  " + ledger[li]);
            }

            // THE MIDDLE LINK (2026-08-30). POSTED -> OFFERED -> TAKEN measures the two ENDS
            // of the exchange and assumes the delivery between them worked. It does not: an
            // answer can fail to reach the X5FIF ring three different ways, and until now two
            // of those logged only under DEBUG_DETAIL and the third - a failed X5SEM spin
            // followed by an UNLOCKED ring write - logged nothing whatsoever. A dropped insert
            // presents at the console as "SINTRAN never came back", i.e. as somebody else's
            // bug, so this line has to be read BEFORE concluding anything about the ND-100.
            TestContext.Out.WriteLine(
                $"----- MON answer delivery ({tag}) ----- {svc?.MonitorAnswerPathReport()}");

            // THE LAST LINK: an answer that reaches the ring still has to WAKE the ND-100.
            // [standoff section 157] The hang site is a 5-word register-only delay loop at
            // 0x12C2..0x12C6 - it contains no load, so it cannot be polling for the answer and
            // can only be left via an interrupt. So "the answer was delivered" and "the ND-100
            // was told" are DIFFERENT claims, and only the first was ever measured.
            //
            // Read as a TRIPLE, never singly (taxonomy #7 - one number cannot be checked):
            //   raises      - input events that latched the request flip-flop
            //   delivered   - times IDENT actually acknowledged the input controller
            //   whileDisabled - events latched while the enable was CLEAR, so the line could
            //                   not fire. IDENT is a ONE-SHOT: it clears the request FF *and*
            //                   the enable, so the driver must re-arm before the next one.
            //
            // raises >> delivered with whileDisabled climbing = events arriving and being
            // latched with nothing fetching them, which looks exactly like silence from the
            // ND-100 side. raises == delivered = the interrupt path is doing its job and the
            // stall is elsewhere; that would REFUTE section 157's hypothesis, which is why the
            // pair is printed rather than a single suggestive number.
            if (_octobus != null)
            {
                TestContext.Out.WriteLine(
                    $"----- octobus input interrupt ({tag}) ----- raises={_octobus.InputIrqRaises} "
                    + $"delivered={_octobus.InputIrqDelivered} "
                    + $"whileDisabled={_octobus.InputIrqRaisedWhileDisabled}");
            }

            var inb = _octobus?.SnapshotInboundFrames();
            TestContext.Out.WriteLine($"----- station->ND-100 frame trace ({tag}) [{inb?.Count ?? 0} frames SINTRAN read] -----");
            if (inb != null)
            {
                int lim = System.Math.Min(inb.Count, 500);
                for (int i = 0; i < lim; i++)
                {
                    ushort fr = inb[i].Frame;
                    TestContext.Out.WriteLine($"  RX 0x{fr:X4} src={inb[i].Src,2} st={(fr >> 8) & 0x3F,2} info=0x{fr & 0xFF:X2} " +
                        $"[{((fr & 0x8000) != 0 ? 'C' : '.')}{((fr & 0x4000) != 0 ? 'B' : '.')}{((fr & 0x80) != 0 ? 'E' : '.')}{((fr & 0x40) != 0 ? 'K' : '.')}{((fr & 0x20) != 0 ? 'M' : '.')}{((fr & 0x10) != 0 ? 'S' : '.')}]");
                }
            }
            // Interleaved ND-100 <-> MPM READ+WRITE trace: this is the whole mailbox
            // handshake in issue order (SINTRAN builds header/ext-block, writes X5ACT:=0,
            // reads back N5STA/version). Ronny: "if you have logging of what sintran
            // reads/writes into the shared memory you will automatically see whats happening".
            var acc = _octobus?.SnapshotMpmAccess();
            TestContext.Out.WriteLine($"----- ND-100<->MPM access trace ({tag}) [{acc?.Count ?? 0} accesses, R=read W=write] -----");
            var accSb = new StringBuilder();
            if (acc != null)
            {
                // FULL trace to the file (the CS-load VPARP is late in the ring); console
                // only the tail, which is where the STOPMIC/LPARP/VPARP/CPURES failure loop
                // and its self-consistency writes live.
                int consoleFrom = System.Math.Max(0, acc.Count - 800);
                for (int i = 0; i < acc.Count; i++)
                {
                    string line = $"  {(acc[i].IsWrite ? 'W' : 'R')} 0x{acc[i].Addr:X8}=0x{acc[i].Val:X4}";
                    accSb.AppendLine(line);
                    if (i >= consoleFrom)
                        TestContext.Out.WriteLine(line);
                }
            }

            // X5ACT activation candidates + the mailbox base we self-discovered from them.
            var cand = St?.SnapshotActivationCandidates();
            TestContext.Out.WriteLine($"----- X5ACT activation candidates ({tag}) [{cand?.Count ?? 0}] -----");
            if (cand != null)
            {
                for (int i = 0; i < cand.Count; i++)
                    TestContext.Out.WriteLine($"  Z 0x{cand[i].Addr:X8} wasMinusOne={cand[i].WasMinusOne}");
            }
            var host = St as RetroCore.CPU.ND500.Servicer.IServicerHost;
            TestContext.Out.WriteLine($"----- discovered mailbox ({tag}) header=0x{host?.MailboxHeaderBase:X8} extBlock=0x{host?.CpuExtensionBlockBase:X8} -----");

            // DIAGNOSTIC 2026-07-20: verify the CARVED deterministic X5ACT address vs the sniff.
            // Formula [carve MAILBOX-ACTIVATION + XMSINIT RP-P2-N500.NPL:732-772; page->byte x2048,
            // anchored: ADRZERO page 004100B = 0x420000 = MpmStart]:
            //   X5ACT_phys = 5FPMAILBOX*2048 + X500DF*2 + cpu*256 + 0x0A
            //   5FPMAILBOX @ ND-100 word 0o111102 (0x9242); X500DF @ N500DF(0o051767)-27 = 0o051734 (0x53DC).
            // ReadMemory32W takes a BYTE address (word<<1). If 5FPMAILBOX reads as a plausible page
            // (0o4100..0o10100 = 2112..4160) the resident is identity-mapped and the formula is checkable.
            // Local safe reads: rwB treats the symbol as an ND-100 WORD (ReadMemory32W wants a BYTE
            // addr = word<<1); rwW passes it straight (in case the API is word-addressed). 0xDEAD = threw.
            ushort RwB(uint word) { try { return _machine.mem.ReadMemory32W(word << 1, false); } catch { return 0xDEAD; } }
            ushort RwW(uint word) { try { return _machine.mem.ReadMemory32W(word, false); } catch { return 0xDEAD; } }
            try
            {
                // VALIDATE the read convention against a KNOWN anchor: ADRZERO (N500DF+0o60 = 0o52047 =
                // 0x5427) must hold page 0o4100 = 2112 = 0x0840. Whichever convention shows 0x0840 is right.
                TestContext.Out.WriteLine(
                    $"----- resident probe ({tag}) ADRZERO@0o52047 byteConv=0x{RwB(0x5427):X4} wordConv=0x{RwW(0x5427):X4} (expect 0x0840=2112) " +
                    $"| N500DF@0o51767=0x{RwB(0x53F7):X4} 5MBBANK@0o4654=0x{RwB(0x9AC):X4} -----");

                // DIAGNOSTIC 2026-07-28: is CNVWADR PATCHED OUT?
                // [carve OCTOBUS-SWAPPER-HANDOFF section 7.6.9-7.6.10]
                // BYPASS (RP-P2-N500.NPL:1009, "Patch n500 code according to CPU type") walks NNTAB:
                //     132343  IF NSAMSON><0 THEN S1; T:=S2 ELSE S3; T:=S4 FI
                // with row  MPIT,124002,MNTTAB,124003,MNCTAB.  So when NSAMSON = 0 it stamps
                // 124003B (=0xA803) over EVERY entry of MNCTAB - the convert-address table - which is
                // every CNVWADR/CNVBYADR site in the ND-500 system. The conversion then does nothing
                // and addresses pass through as raw 5MPM offsets. That is exactly the swapper symptom
                // (SWPINFO = 0x00008E30 = the unconverted offset, no bank applied).
                //
                // NSAMSON is only non-zero if PH-P2-OPPSTART.NPL:063154 saw the octobus and stamped
                // CPUAVAILABLE with SAMSON (063201), which RP-P2-N500.NPL:132214 then counts.
                //
                // NNC24 (0o145171) is the CNVWADR site inside 5ACTSWAPPER - the one on the swapper's
                // own path. NNC06 (0o134051) is the one in SWMESS. If either reads 0xA803 the site was
                // overwritten and section 7.6.9 is CONFIRMED; if neither did, 7.6.9 is dead and the
                // 5MBBANK story (section 7.6.8) is back in play.
                const ushort PATCHED_OUT = 0xA803;   // 124003B, the -mudom stamp

                // FIND THE READ CONVENTION FIRST - do not trust any value until an anchor proves it.
                // The RwB/RwW physical reads above are NOT valid for resident symbols: their own
                // anchor (ADRZERO must hold page 0o4100 = 0x0840) reads 0x0000 in both conventions,
                // because SYMBOL-1-LIST/SYMBOL-2-LIST addresses describe the PIT-MAPPED resident
                // image, not physical memory [sintran-carving trap 5]. So sweep the page tables.
                //
                // ANCHOR: MNCTAB (0o11773) is an INTEGER ARRAY whose elements are literally the
                // NNCnn patch-site addresses (DP-P2-VARIABLES.NPL:211). Every one of those is an
                // independently-known symbol, so a correct mapping must reproduce the whole run:
                //     MNCTAB[0]=NNC01=0o022616  [1]=NNC02=0o022647  [2]=NNC03=0o022667
                //     [3]=NNC04=0o022747        [4]=NNC05=0o133066  [5]=NNC06=0o134051
                // Six consecutive matches cannot happen by accident - that is the validate-against-
                // known-slots rule [sintran-carving trap 2].
                ushort[] mnctabExpect = { 0x258E, 0x25A7, 0x25B7, 0x25E7, 0xB636, 0xB829 };
                var nd100 = _machine.Dbg_Cpu;

                int foundPil = -1; bool foundApt = false; bool found = false;
                for (int pil = 15; pil >= 0 && !found; pil--)
                {
                    for (int apt = 0; apt < 2 && !found; apt++)
                    {
                        bool allMatch = true;
                        for (int i = 0; i < mnctabExpect.Length; i++)
                        {
                            ushort? got = nd100.Dbg_ReadVirtualWord(0x13FBu + (uint)i, apt != 0, pil);
                            if (got == null || got.Value != mnctabExpect[i]) { allMatch = false; break; }
                        }
                        if (allMatch) { found = true; foundPil = pil; foundApt = apt != 0; }
                    }
                }

                if (!found)
                {
                    // Report the failure loudly rather than printing numbers that mean nothing.
                    var sb2 = new StringBuilder($"----- CNVWADR patch probe ({tag}) NO VALID MAPPING FOUND for MNCTAB@0o11773; " +
                                                $"expected 258E 25A7 25B7 25E7 B636 B829. Samples: ");
                    for (int pil = 14; pil >= 12; pil--)
                        for (int apt = 0; apt < 2; apt++)
                            sb2.Append($"[pil{pil}{(apt != 0 ? "D" : "I")}]=0x{nd100.Dbg_ReadVirtualWord(0x13FBu, apt != 0, pil)?.ToString("X4") ?? "unmapped"} ");
                    TestContext.Out.WriteLine(sb2.ToString() + "-----");
                }
                else
                {
                    // Mapping proven - now the values mean something.
                    ushort? Rv(uint w) => nd100.Dbg_ReadVirtualWord(w, foundApt, foundPil);
                    string Fmt(uint w) => Rv(w) is ushort v ? $"0x{v:X4}" : "unmapped";

                    // CODE MUST BE READ THROUGH I-SPACE. [standoff 236]
                    //
                    // Rv above reads through whichever space the mapping search settled on, and it
                    // settles on D-space/APT - correct for NSAMSON, 5MBBANK, 5FPMAILBOX and ADRZERO,
                    // which are DATA. NNC24, NNC06 and the LNEWSWAP words are CODE, and on separate
                    // I/D they live in I-space (PT). Read through APT they returned 0x0000 - not
                    // "unmapped", which is what makes it dangerous: a mapped read of the wrong page
                    // table produces a plausible-looking zero.
                    //
                    // That zero was then interpreted as "not 124003B, so CNVWADR is NOT patched out"
                    // (standoff 234), and the same zeros made the LNEWSWAP code dump read as an
                    // all-zero mystery. One wrong page table, two wrong conclusions.
                    //
                    // Both spaces are printed from here on so the reading is self-validating: a code
                    // address that is zero in one space and an instruction in the other says which
                    // space is right, and a probe that cannot show a non-zero instruction ANYWHERE
                    // has not earned the right to be quoted.
                    ushort? RvCode(uint w) => nd100.Dbg_ReadVirtualWord(w, false, foundPil);
                    string FmtCode(uint w) => RvCode(w) is ushort v ? $"0x{v:X4}" : "unmapped";

                    ushort? nnc24 = RvCode(0xCA79), nnc06 = RvCode(0xB829);

                    // THE CNVWADR BODY ITSELF. [standoff 238]
                    //
                    // Measured at the instruction (standoff 237): 133647 loads A:=5MBBANK, the site
                    // calls CNVWADR, and at the STDTX two words later A is ZERO while T still holds
                    // the correct bank 0o41. The classic lane's equivalent store keeps the bank
                    // (SWPINFO=0x00210718 vs octobus 0x00008E30). The sites are NOT patched - both
                    // read 0xD986, not the 124003B (0xA803) stamp - so the routine is genuinely
                    // entered and genuinely returns A=0. The only thing left to read is the routine.
                    //
                    // CNVWADR=0o055160 (=0x5A70) from N500-SYMBOLS L07/M06 (one of the few symbols
                    // longer than 5 chars, so it is not a truncation collision). CNVBYADR sits
                    // beside it. Dumped raw, no decode, for the reason the LNEWSWAP dump gives: a
                    // wrong decode printed as a mnemonic reads as fact.
                    //
                    // I-space, because this is CODE - reading it through APT is what produced the
                    // all-zero dumps that cost standoffs 234 and 235.
                    {
                        var body = new System.Text.StringBuilder();
                        body.Append("----- CNVWADR BODY @0o055160 (I-space, raw, no decode) -----");
                        for (uint w = 0x5A70; w < 0x5A70 + 24; w++)
                            body.Append($"  {Numeric.Num2Str((ushort)w)}={FmtCode(w)}");
                        TestContext.Out.WriteLine(body.ToString());

                        // The call sites in context: the macro expansion around each, so "is this a
                        // JPL to 0o55160" can be answered rather than assumed from one word.
                        var site = new System.Text.StringBuilder();
                        site.Append("----- CNVWADR SITE CONTEXT (I-space) NNC06@0o134051:");
                        for (uint w = 0xB825; w <= 0xB82D; w++)
                            site.Append($"  {Numeric.Num2Str((ushort)w)}={FmtCode(w)}");
                        site.Append(" | NNC24@0o145171:");
                        for (uint w = 0xCA75; w <= 0xCA7D; w++)
                            site.Append($"  {Numeric.Num2Str((ushort)w)}={FmtCode(w)}");
                        site.Append(" -----");
                        TestContext.Out.WriteLine(site.ToString());
                    }
                    ushort? nnc24d = Rv(0xCA79), nnc06d = Rv(0xB829);
                    TestContext.Out.WriteLine(
                        $"----- CNVWADR sites BOTH SPACES ({tag}) NNC24@0o145171 I-space={FmtCode(0xCA79)} D-space={Fmt(0xCA79)}"
                        + $" | NNC06@0o134051 I-space={FmtCode(0xB829)} D-space={Fmt(0xB829)} -----");
                    TestContext.Out.WriteLine(
                        $"----- CNVWADR patch probe ({tag}) MAPPING pil={foundPil} {(foundApt ? "D-space/APT" : "I-space/PT")} (MNCTAB anchor: 6/6) -----");
                    TestContext.Out.WriteLine(
                        $"----- NSAMSON@0o11250={Fmt(0x12A8)} N5CPU@0o11247={Fmt(0x12A7)} " +
                        $"5MBBANK@0o4654={Fmt(0x9AC)} 5FPMAILBOX@0o111102={Fmt(0x9242)} ADRZERO@0o52047={Fmt(0x5427)} " +
                        // N500DF READ A SECOND TIME, HERE, ON PURPOSE.
                        //
                        // The early "resident probe" line reads it once and reports 0x0000, which
                        // reads as "the ND-500 datafield pointer is null". It is not evidence of
                        // that. ADRZERO sits in the SAME early line, also reads 0x0000 there, and
                        // reads 0x0840 by the time this later line runs - so a cell of that class is
                        // demonstrably uninitialised at the early probe, and the single early sample
                        // of N500DF says only when the probe fired.
                        //
                        // A value read once, early, that is known to change is uninformative AND
                        // does not look uninformative - it renders with an address and a value like
                        // any measurement. Printing it at both points is the whole fix.
                        // [standoff 176c]
                        $"N500DF@0o51767={Fmt(0x53F7)} (early read was 0x0000) -----");
                    // 5ACTSWAPPER reloads X between its WN5ST write and its RN5ST read:
                    //   0o145176  JPL I -> WN5ST     writes N5STA on the node passed in X
                    //   0o145177  LDX I 154          X := mem[mem[0o145353]] = mem[0o110054]
                    //   0o145200  JPL I -> RN5ST     reads N5STA of the RELOADED X
                    // So the node written and the node gated against PSWWAIT(7) may differ,
                    // which decides whether the two-node split (0x428D30 vs 0x428E30) is the
                    // defect or the design. The S3SMPIT file image at 0o110054 holds 0o135115,
                    // which is not a plausible node address - but that is the LOAD image, and a
                    // pointer variable is written at runtime. Only a live read settles it, so
                    // print the pointer word and the cell it names. [standoff 199]
                    TestContext.Out.WriteLine(
                        $"----- 5ACTSWAPPER X-reload: ptr@0o145353={Fmt(0xCAEB)} "
                        + $"cell@0o110054={Fmt(0x902C)} "
                        + $"(node addrs seen: swMsg=0x428D30 -> 0o43230, swpInfo=0x428E30 -> 0o43430) -----");
                    // THE INSTRUCTION THAT ZEROES SWPINFO, NAMED FROM THE BYTES THAT RUN.
                    // Placed HERE, beside a probe this exact test is known to reach: the first
                    // attempt hooked the dump to DumpMbBank("after-start-swapper"), which this
                    // NoStartSwapper fixture never calls, so it printed nothing and the absence
                    // looked like a finding. A dump is only evidence from a line that executes.
                    //
                    // Both candidate windows: 0o135470 raw from the NPL listing, and 0o135670
                    // = listing + 0o200, the MP-P2-N500 relocation. Whichever carries a
                    // recognisable LNEWSWAP prologue is the real address, so this also tests the
                    // mapping for this specific line. No decode here on purpose - a wrong decode
                    // printed as a mnemonic reads as fact; raw octal forces it to be done
                    // deliberately against the manual. [standoff 219b]
                    for (uint wbase = 0xBB38; wbase <= 0xBBB8; wbase += 0x80)
                    {
                        var cw = new System.Text.StringBuilder();
                        cw.Append($"----- LNEWSWAP code words at {Numeric.Num2Str((ushort)wbase)}");
                        cw.Append(wbase == 0xBBB8 ? " (listing + 0o200) -----" : " (raw listing) -----");
                        // I-space: this is CODE. Reading it through APT gave all zeros and made
                        // this dump look like a finding. [standoff 236]
                        for (uint w = wbase; w <= wbase + 10; w++)
                        {
                            cw.Append($"  {Numeric.Num2Str((ushort)w)}={FmtCode(w)}");
                        }
                        TestContext.Out.WriteLine(cw.ToString());
                    }
                    TestContext.Out.WriteLine(
                        $"----- NNC24@0o145171={(nnc24 is ushort a ? $"0x{a:X4}" : "unmapped")}{(nnc24 == PATCHED_OUT ? "  <<< PATCHED OUT (124003B)" : "")} " +
                        $"| NNC06@0o134051={(nnc06 is ushort b ? $"0x{b:X4}" : "unmapped")}{(nnc06 == PATCHED_OUT ? "  <<< PATCHED OUT (124003B)" : "")} -----");

                    // WHY IS N5CPU 0? The scan at RP-P2-N500.NPL:132211-132255 walks the CPU datafields
                    // S5CPUDF..E5CPUDF and counts a CPU only when
                    //     X.CPUAVAILABLE /\ 5CPUTYPE = SAMSON
                    // Symbol values (L07, 5-char truncated names): 5CPUT(5CPUTYPE)=0o7 is a MASK on the
                    // low 3 bits, SAMSO(SAMSON)=0o3, CPUAV(CPUAVAILABLE)=offset 0o27, 5ALIV(5ALIVE)=bit
                    // 0o15 (13), 5CPUD(5CPUDFSZ)=0o46=38 words. S5CPUDF=0o052222, E5CPUDF=0o052404, so
                    // the loop covers FOUR datafields at 0o52222, 0o52270, 0o52336, 0o52404.
                    //
                    // The only writer of the SAMSON type is PH-P2-OPPSTART.NPL:063201, inside the octobus
                    // presence branch: CPUAVAILABLE/\140000\/SAMSON - i.e. keep bits 14-15, force type=3.
                    // So this dump says exactly where the chain breaks:
                    //   type==3          -> the octobus probe DID fire; N5CPU was zeroed later
                    //   type!=3 or all 0 -> the probe never marked any CPU, and that is the root cause
                    const uint S5CPUDF = 0x5492, CPUDFSZ = 38, CPUAVAIL_OFF = 23;
                    var cpuSb = new StringBuilder($"----- SAMSON CPU scan ({tag}) [5CPUTYPE mask=0o7, SAMSON=0o3, 5ALIVE=bit13] -----\n");
                    for (uint i = 0; i < 4; i++)
                    {
                        uint dfBase = S5CPUDF + i * CPUDFSZ;
                        ushort? av = Rv(dfBase + CPUAVAIL_OFF);
                        if (av == null)
                        {
                            cpuSb.AppendLine($"    CPU{i} df@0o{Convert.ToString(dfBase, 8)} CPUAVAILABLE = unmapped");
                            continue;
                        }
                        int type = av.Value & 7;
                        bool alive = (av.Value & (1 << 13)) != 0;
                        // MIFLAG / MUDOM - THE 500-vs-5000 GATE, and it must be read DIRECTLY.
                        //
                        // XMSINIT (RP-P2-N500.NPL:757) builds X5STA (station number), X5ACC (ACCP
                        // buffers), X5OCT (octobus buffers) and X5HWB (HW buffers) ONLY inside
                        //     IF MSDFCPU.MIFLAG BIT MUDOM THEN ... FI
                        // and MUDOM has exactly ONE writer in the whole SINTRAN source,
                        // PH-P2-OPPSTART.NPL:3933, reached only when the IOX 100406 octobus
                        // presence probe returns A=0 and bit 3 (data ready) then comes up.
                        //
                        // No MUDOM -> the octobus mailbox extension is never built -> 3RMICV is
                        // never answered -> "ND-5000 timeout: ACCP was terminated; Microprogram has
                        // stopped" fires BEFORE any monitor command is typed. That is the symptom
                        // this lane opens every single run with.
                        //
                        // WHY IT IS READ HERE AND NOT INFERRED: CPUAVAILABLE/SAMSON is set on the
                        // line AFTER MUDOM in that same block, so "type=3 (SAMSON)" on the line
                        // above proves the scan found SAMSON and proves NOTHING about MUDOM.
                        // Inferring one from the other is the mistake this probe exists to stop.
                        //
                        // MIFLAG sits at datafield offset 0o177770, which is -8 as a 16-bit signed
                        // value, so it is BELOW the datafield base (l07-kallsyms "MIFLA" = 0o177770,
                        // "MUDOM" = 0o1 = the bit number). Read it as base-8, not base+0o177770.
                        const uint MIFLAG_NEG_OFF = 8;   // MIFLAG = datafield - 8
                        const int MUDOM_BIT = 1;
                        ushort? mif = Rv(dfBase - MIFLAG_NEG_OFF);
                        string mudom = mif == null
                            ? "MIFLAG=unmapped"
                            : $"MIFLAG=0x{mif.Value:X4} MUDOM={((mif.Value & (1 << MUDOM_BIT)) != 0 ? "SET" : "CLEAR")}";
                        cpuSb.AppendLine($"    CPU{i} df@0o{Convert.ToString(dfBase, 8)} CPUAVAILABLE=0x{av.Value:X4} " +
                                         $"type={type}{(type == 3 ? " (SAMSON)" : "")} alive={alive}" +
                                         $"  {mudom}" +
                                         $"{(type == 3 ? "  <<< would be COUNTED by the scan" : "")}");
                    }
                    TestContext.Out.WriteLine(cpuSb.ToString().TrimEnd());

                    // DID THE SCAN EVER RUN? This must be answered BEFORE concluding anything from
                    // NSAMSON/N5CPU being 0, because 0 is also their never-initialised value.
                    //
                    // 5CONOMD (RP-P2-N500.NPL:132206) starts with "0=:NSAMSON=:N5CPU" and then counts.
                    // Every CPU here reads type=SAMSON, so IF the scan had run, NSAMSON would be 4.
                    // It reads 0 - so the scan probably never ran at all.
                    //
                    // 5CONOMD is called ONLY from INZ500 (5P-P2-MON60.NPL:027013), guarded by
                    //     IF 5MSINIT NBIT 5CHALIVE THEN CALL 5CONOMD ... 5MSINIT BONE 5CHALIVE
                    // and INZ500 itself has exactly ONE caller: the MON 60B dispatcher at
                    // 5P-P2-MON60.NPL:030452 ("INITIALIZE ND-500 SYSTEM IF NOT DONE"). So the ND-500
                    // is only brought up when a MON 60B function is actually issued.
                    //
                    // 5MSINIT @ 0o111100 (0x9240). Bits: 5CHALIVE(5CHAL)=3, 5ALBUF(5ALBU)=1.
                    //   5CHALIVE SET   -> 5CONOMD DID run and still counted nothing -> the CMSYSPAR
                    //                     ACK / CON5IDENT reply path is the real fault.
                    //   5CHALIVE CLEAR -> INZ500 never ran; N5CPU=0 just means "ND-500 never started",
                    //                     and implementing an ACK would be fixing the wrong thing.
                    ushort? msinit = Rv(0x9240);
                    if (msinit == null)
                        TestContext.Out.WriteLine($"----- 5MSINIT@0o111100 = unmapped ({tag}) -----");
                    else
                    {
                        bool chalive = (msinit.Value & (1 << 3)) != 0;
                        bool albuf = (msinit.Value & (1 << 1)) != 0;

                        // Verdict must consider BOTH "did the scan run" AND "what did it count".
                        // An earlier version keyed only off 5CHALIVE and therefore printed
                        // "counted nothing -> the ACK is the fault" even on a run where the scan
                        // had found 4 SAMSON CPUs with 1 alive. Zero and non-zero are different
                        // answers; do not collapse them.
                        ushort nsamson = Rv(0x12A8) ?? 0;
                        ushort n5cpu = Rv(0x12A7) ?? 0;
                        string verdict;
                        if (!chalive)
                            verdict = "INZ500 NEVER RAN -> the zeros are uninitialised, NOT faults. " +
                                      "Nothing here is diagnostic until a MON 60B is issued.";
                        else if (nsamson == 0)
                            verdict = "5CONOMD RAN but found NO SAMSON CPU -> the octobus presence/type path is the fault.";
                        else if (n5cpu == 0)
                            verdict = $"5CONOMD RAN, found {nsamson} SAMSON CPU(s), but NONE alive -> " +
                                      "the CMSYSPAR/CON5IDENT ACK path is the fault.";
                        else
                            verdict = $"OK: {nsamson} SAMSON CPU(s), {n5cpu} alive -> ND-500 subsystem initialised.";

                        TestContext.Out.WriteLine(
                            $"----- 5MSINIT@0o111100=0x{msinit.Value:X4} ({tag}) 5CHALIVE={chalive} 5ALBUF={albuf} -> {verdict} -----");
                    }
                }
                // CORRECTED 2026-07-28, two bugs that hid each other:
                //
                // 1. READ PATH. RwB/RwW are RAW PHYSICAL reads and are WRONG for resident symbols
                //    (they return 0 - see the anchor line above, which expects ADRZERO=0x0840 and
                //    gets 0x0000). Resident symbols live in the PIT-mapped image and must be read
                //    THROUGH THE MMU. With 5FPMAILBOX reading 0, everything below was garbage.
                //
                // 2. DOUBLE-COUNTED BASE. 5FPMAILBOX is an ABSOLUTE ND-100 page number, so
                //    5FPMAILBOX*2048 is already the absolute byte address (page 2129 -> 0x428000).
                //    The old expression added MpmStart (0x420000) on top of that. Invisible while
                //    5FPMAILBOX was 0; a 4 MB error the moment it became real.
                //
                // Correct: X5ACT_phys = 5FPMAILBOX*2048 + X500DF*2 + cpu*256 + 0x0A
                if (TryFindResidentMapping(nd100, out int cPil, out bool cApt))
                {
                    ushort fpmail = nd100.Dbg_ReadVirtualWord(0x9242, cApt, cPil) ?? 0;
                    ushort npmail = nd100.Dbg_ReadVirtualWord(0x9243, cApt, cPil) ?? 0;
                    ushort x500df = nd100.Dbg_ReadVirtualWord(0x53DC, cApt, cPil) ?? 0;
                    // THE X500DF TERM IS A DOUBLE-COUNT. Removed 2026-08-30.
                    //
                    // This line printed "MISMATCH (delta 0x8800)" on every run and I read that as
                    // evidence the station had the mailbox in the wrong place. It is the DIAGNOSTIC
                    // that is wrong.
                    //
                    // 5FPMAILBOX is a PAGE number, so fpmail<<11 is already an ABSOLUTE physical
                    // byte address: 0x851 * 2048 = 0x428800. The station derives the same header
                    // from the control store as mpmStart + START_MESS = 0x420000 + 0x8800 =
                    // 0x428800 (ConfigureMailboxFromControlStore - START_MESS is word 0o26's LARG,
                    // which SINTRAN patches with the real window offset; NOT a 0xFFFF->0 sniff).
                    // The two agree exactly.
                    //
                    // And X500DF<<1 = 0x4400*2 = 0x8800 IS START_MESS. Adding it puts the window
                    // offset in twice, and the delta it produced was therefore always exactly
                    // X500DF<<1 - a constant, which is the tell that it is arithmetic and not a
                    // machine state.
                    uint x5actCarved = ((uint)fpmail << 11) + (1u << 8) + 0x0A;
                    uint x5actDisc = (host?.CpuExtensionBlockBase ?? 0) + 0x0A;
                    TestContext.Out.WriteLine(
                        $"----- CARVED mailbox ({tag}) 5FPMAILBOX=0x{fpmail:X4}(page {fpmail}) 5NPMAILBOX={npmail} " +
                        $"X500DF=0x{x500df:X4} (NOT added - it equals START_MESS, see note) " +
                        $"-> X5ACT_carved=0x{x5actCarved:X8}  vs CS-derived X5ACT=0x{x5actDisc:X8}" +
                        $"  {(x5actCarved == x5actDisc ? "MATCH" : $"MISMATCH (delta 0x{(x5actCarved > x5actDisc ? x5actCarved - x5actDisc : x5actDisc - x5actCarved):X})")} -----");
                }
                else
                {
                    TestContext.Out.WriteLine(
                        $"----- CARVED mailbox ({tag}) SKIPPED - no valid resident MMU mapping found -----");
                }
                DumpMbBank(tag);
                // Hex window around 5FPMAILBOX (0o111100..) to see if the region has ANY live data.
                var rsb = new StringBuilder($"----- resident dump @0o111100 ({tag}): ");
                for (uint i = 0; i < 8; i++) rsb.Append($"{RwB(0x9240 + i):X4} ");
                TestContext.Out.WriteLine(rsb.ToString() + "-----");
            }
            catch (Exception ex) { TestContext.Out.WriteLine($"----- CARVED mailbox read failed: {ex.Message} -----"); }

            // THE ACTUAL-CORRECT-WAY probe: what the microcode itself reads. Dump control-store page-0
            // system-parameter words 020..027 AS LOADED. START_MESS (026) = mailbox window offset that
            // SINTRAN patches before the ACCP burns the CS; on-disk placeholder = 0x2000. If 026 != 0x2000
            // it is PATCHED and that value IS the mailbox base; if == 0x2000 the mechanism is elsewhere.
            var stCs = St;
            if (stCs != null)
            {
                for (int wnum = 0x10 /*020B*/; wnum <= 0x17 /*027B*/; wnum++) // page-0 system-param words
                {
                    var hw = stCs.ControlStoreWord(wnum);
                    if (hw != null)
                        TestContext.Out.WriteLine($"----- CS word 0o{Convert.ToString(wnum, 8)} = {hw[0]:X4} {hw[1]:X4} {hw[2]:X4} {hw[3]:X4} {hw[4]:X4} {hw[5]:X4} {hw[6]:X4} {hw[7]:X4} -----");
                }
                // 025 SAMSON_CPU and 026 START_MESS specifically (octal 025=0x15, 026=0x16):
                var w25 = stCs.ControlStoreWord(0x15);
                var w26 = stCs.ControlStoreWord(0x16);
                if (w25 != null && w26 != null)
                    TestContext.Out.WriteLine($"----- SAMSON_CPU(025) hw = {w25[0]:X4} {w25[1]:X4} {w25[2]:X4} {w25[3]:X4} {w25[4]:X4} {w25[5]:X4} {w25[6]:X4} {w25[7]:X4} | START_MESS(026) hw = {w26[0]:X4} {w26[1]:X4} {w26[2]:X4} {w26[3]:X4} {w26[4]:X4} {w26[5]:X4} {w26[6]:X4} {w26[7]:X4}  (placeholder START_MESS=0x2000) -----");
            }

            // Is the self-discovered ext-block a REAL mailbox structure? Dump X5BEX/X5ACT/X5PRO there.
            var stDbg = St;
            if (stDbg != null && host != null)
            {
                uint eb = host.CpuExtensionBlockBase;
                TestContext.Out.WriteLine(
                    $"----- ext-block@0x{eb:X8}: X5BEX={stDbg.ReadNd100Word(eb):X4},{stDbg.ReadNd100Word(eb + 2):X4} " +
                    $"X5ACT={stDbg.ReadNd100Word(eb + 10):X4} X5PRO={stDbg.ReadNd100Word(eb + 12):X4} -----");

                // ALL per-CPU extension blocks, not just the one we walk (2026-07-29).
                // MEASURED: startSeen=0 - SINTRAN's 3START never reaches the servicer's start
                // handler, while OTHER micro-functions on the same walk are processed fine. This
                // machine reports NSAMSON=4 and N5CPU=1, so if SINTRAN queues the swapper start
                // on a DIFFERENT CPU's extension block than the one we walk, we would miss
                // exactly that message and see everything else - which is the symptom. The blocks
                // are 0o400 = 256 bytes apart from the mailbox header, first block dummy.
                // Did the ND-100 ever put anything NON-ZERO into the PHYSWR SOURCE BUFFER?
                // The copy log shows every PHYSWR moving 0x00000000 out of b=0x42CC00 into low
                // ND-500 physical memory. Two very different explanations: (a) the ND-500 Monitor
                // genuinely writes zeros there, or (b) we compute the buffer-side address wrongly
                // (both addrA and addrB get + Nd500AddressBase) and are reading zeros from a place
                // nobody filled. The never-evicted writes-only log covers this window, so ask it.
                var bufLog = _octobus?.SnapshotWriteLog();
                if (bufLog != null)
                {
                    int hits = 0, nonZero = 0;
                    string last = "(none)";
                    for (int i = 0; i < bufLog.Count; i++)
                    {
                        uint a = bufLog[i].Addr;
                        if (a < 0x0042CBF0u || a >= 0x0042CC40u) continue;
                        hits++;
                        if (bufLog[i].Val != 0) { nonZero++; last = $"0x{a:X8}=0x{bufLog[i].Val:X4}"; }
                    }
                    TestContext.Out.WriteLine(
                        $"----- PHYSWR source-buffer writes [0x42CBF0..0x42CC40): {hits} total, " +
                        $"{nonZero} NON-ZERO, last non-zero {last} -----");
                }

                // THE 0o201 LIST (handoff 7.6.2/7.6.3). The swapper walks a list in PHYSICAL
                // memory whose head word it reads from its DSEG at VA 0x08026214, counts elements
                // whose HALFWORD AT +8 is 1, and calls SWPFATAL with 0o201 when it counts NONE.
                // Captured live, the head is 0x24 and the single element at PA 0x24 has +8 = 0.
                // A physical address that low routes into the shared MPM window, so it is visible
                // from the ND-100 side at MpmStart + PA. Dump the head neighbourhood so we can see
                // whether SINTRAN ever fills the flag in, and what the links look like.
                for (uint off = 0x20; off <= 0x40; off += 4)
                {
                    uint a = MpmStart + off;
                    TestContext.Out.WriteLine(
                        $"----- 201B-list @PA 0x{off:X4} (mpm 0x{a:X8}): " +
                        $"{stDbg.ReadNd100Word(a):X4} {stDbg.ReadNd100Word(a + 2):X4} " +
                        $"| +4 link={stDbg.ReadNd100Word(a + 4):X4},{stDbg.ReadNd100Word(a + 6):X4} " +
                        $"| +8 flag={stDbg.ReadNd100Word(a + 8):X4} -----");
                }

                uint hdrBase = host.MailboxHeaderBase;
                if (hdrBase != 0)
                {
                    for (uint slot = 0; slot <= 4; slot++)
                    {
                        uint blk = hdrBase + 0x100u * slot;
                        ushort bexHi = stDbg.ReadNd100Word(blk);
                        ushort bexLo = stDbg.ReadNd100Word(blk + 2);
                        // SLOT 0 IS THE MAILBOX HEADER, NOT A CPU EXTENSION BLOCK. The loop starts
                        // at MailboxHeaderBase, and the per-CPU extension blocks begin one 0x100
                        // stride later - the run's own "discovered mailbox" line says so
                        // (header=0x00428800 extBlock=0x00428900). Decoding the header through the
                        // X5BEX/X5ACT/X5PRO field names yields a plausible row that means nothing,
                        // and on 2026-08-30 that row (X5PRO=0000) was read as a CPU's X5PRO and a
                        // whole theory about XTER500 never exiting was built on it. Labelled
                        // explicitly so the next reader cannot make the same mistake.
                        // [standoff sections 61/62]
                        string what = slot == 0
                            ? "HEADER (NOT a CPU block - the field names below do NOT apply)"
                            : $"extblk[{slot - 1}] (CPU {slot})";
                        TestContext.Out.WriteLine(
                            $"----- {what} @0x{blk:X8}: X5BEX={bexHi:X4},{bexLo:X4} " +
                            $"X5ACT={stDbg.ReadNd100Word(blk + 10):X4} X5PRO={stDbg.ReadNd100Word(blk + 12):X4} " +
                            $"{(bexHi == 0 && bexLo == 0 ? "(empty queue)" : "QUEUE NON-EMPTY")} -----");
                    }
                }
                // Servicer-walk diagnostic: did the Clock poll run, see X5ACT==0, and how does X5BEX decode?
                TestContext.Out.WriteLine(
                    $"----- servicer walk ({tag}) polls={stDbg.DbgServicePolls} active(x5act==0)={stDbg.DbgServiceActive} " +
                    $"lastWalk=[{stDbg.DbgLastWalk}] -----");
                // PER-DOORBELL history: one line per X5ACT:=0 activation, captured at doorbell time.
                // Decides whether the RSTAT message (N5STA=1) is present-then-freed vs posted elsewhere.
                var walks = stDbg.SnapshotDoorbellWalks();
                TestContext.Out.WriteLine($"----- doorbell walks ({tag}) [{walks.Count}] -----");
                for (int wi = 0; wi < walks.Count; wi++)
                    TestContext.Out.WriteLine($"  DW {walks[wi]}");
            }
            // NEVER-EVICTED writes-only log: the read+write ring above wraps many times over
            // during CS-load, so the EARLY mailbox-init writes (X5BEX / N5STA / queue-node body)
            // are long gone by the dump. This unbounded writes-only view keeps them all. Print a
            // console SUMMARY of just the mailbox neighbourhood (ext-block 0x428900, header
            // 0x428800, queue nodes 0x42BExx/0x42C1xx) plus any write of N5STA=MSGN500(1)=0x0001
            // anywhere - the decisive question is whether SINTRAN EVER posts a real ND-500 message
            // or only inits the free-list head. [diag 2026-07-21]
            var wl = _octobus?.SnapshotWriteLog();
            var wlSb = new StringBuilder();
            int mbWrites = 0, staOneWrites = 0;
            if (wl != null)
            {
                // Each entry now carries the ND-100 CALLER CONTEXT (commit-mate of the octobus
                // ContextSource change, 2026-08-29): Ctx low half = program counter, high half =
                // interrupt level. Printed on every line so the log can NAME the writer of a
                // frame instead of only proving that one exists. Both are OCTAL here, because
                // every SINTRAN symbol table and every kallsyms address is octal - printing a
                // hex PC guarantees the next step is a radix conversion by hand.
                //
                // The tally below is a WRITER HISTOGRAM keyed on (PIL, PC). One count on its own
                // cannot be checked; a histogram with a total that must equal wl.Count can.
                var writers = new System.Collections.Generic.Dictionary<uint, int>();
                var callers = new System.Collections.Generic.Dictionary<ushort, int>();
                for (int i = 0; i < wl.Count; i++)
                {
                    uint a = wl[i].Addr; ushort v = wl[i].Val; uint ctx = wl[i].Ctx;
                    uint pc = ctx & 0xFFFFu, pil = (ctx >> 16) & 0xFu, thr = (ctx >> 20) & 0xFFu;
                    ushort lret = wl[i].Lret;
                    wlSb.AppendLine(
                        $"  W 0x{a:X8}=0x{v:X4}  pc={Convert.ToString(pc, 8)}B pil={pil} thr={thr}"
                        + $" L={Convert.ToString(lret, 8)}B");
                    bool inMbNbhd = a >= 0x00428000 && a < 0x0042D000;
                    if (inMbNbhd) mbWrites++;
                    if (v == 0x0001 && inMbNbhd) staOneWrites++;
                    writers.TryGetValue(ctx, out int c);
                    writers[ctx] = c + 1;
                    // Keyed on the CALLER's return address, not the callee's PC. A shared helper
                    // with nine call sites is named perfectly by the PC histogram and still tells
                    // nobody which loop is spinning.
                    callers.TryGetValue(lret, out int cc);
                    callers[lret] = cc + 1;
                }
                // ── IS THE ND-500 PROGRAM'S DATA ACTUALLY IN THE SHARED 5MPM? ────────────────
                //
                // WHY THIS EXISTS (B12, 2026-09-07). Traced end to end, S3SM5 services the
                // forwarded monitor call like this:
                //   126133  LDD ,X 44        an ND-500 address out of message words 0o44/0o45
                //   126134..126136  + 4      -> the POINTER half of a [Length:4][Pointer:4] descriptor
                //   126137  JPL -> 0o63746   fetch it: LDD ,B -65 (bank 0o41, word 0o64000), LDDTX
                //   126143  JPL -> 0o53701   validate the fetched value as an ND-500 address
                //   126144  JMP -> 0o66061   the FAILURE arm -> 0o66147 SAA 153 -> FUNCV = 153B
                // The fetch returns ZERO. Bank 0o41 (= 5MBBANK, measured 0x0021 = 33) word 0o64000
                // is ND-100 physical 0x0042D000, and with ADRZERO putting ND-500 physical 0 at
                // ND-100 0x420000 that is ND-500 physical 0xD000.
                //
                // So SINTRAN translates the descriptor address into the shared window and reads
                // zeros. Either the program's data is not in the 5MPM at all, or it is somewhere
                // else in it. A scan for the filename bytes settles which, and it is the one
                // question a PC trace cannot answer - the bytes are either present or they are not.
                //
                // Deliberately searched over the WHOLE window, not just near the expected address:
                // "not at 0x42D000" and "nowhere in the 5MPM" are completely different defects and
                // a targeted peek cannot tell them apart.
                string mpmNeedle = Environment.GetEnvironmentVariable("RETROCORE_ND5000_MPMFIND") ?? "LEDINIT";
                if (_octobus.DeviceRAM != null && mpmNeedle.Length > 0)
                {
                    byte[] needle = new byte[mpmNeedle.Length];
                    for (int i = 0; i < mpmNeedle.Length; i++) needle[i] = (byte)mpmNeedle[i];
                    var found = new System.Collections.Generic.List<uint>();
                    for (uint off = 0; off + (uint)needle.Length <= MpmSize && found.Count < 24; off++)
                    {
                        uint at = MpmStart + off;
                        if (_octobus.DeviceRAM.Read(at) != needle[0]) continue;
                        bool all = true;
                        for (int k = 1; k < needle.Length; k++)
                            if (_octobus.DeviceRAM.Read(at + (uint)k) != needle[k]) { all = false; break; }
                        if (all) found.Add(at);
                    }
                // THE GUEST CODE AT THE MICROWORD PARK. [task #5, 2026-09-07]
                //
                // Both lanes park the ND-500 at the SAME guest PC 0x08008255 - that is the
                // swapper's normal WAIT point, and the macro lane sits there too (stopMode=WAIT,
                // PS=3) and wakes repeatedly. The difference is what the MICROCODE does: the
                // microword round sits at mpc=0o103 = DUMMY, the illegal-instruction dead end,
                // and never leaves.
                //
                // And the census says the swapper never does any real work there:
                //   macro      micfu[1B:2 12B:1 23B:1 24B:2 30B:12 31B:13] swpfu[LNEWSWAP:3]
                //   microword  micfu[1B:7 24B:1]                          swpfu[LNEWSWAP:1]
                // NO 30B/31B at all on the microword lane - not one physical page copy.
                //
                // pcb_pia is SET on BOTH lanes (measured: dom0@0x004940C8 = 0x01), so PIA is NOT
                // the difference and the "PIA clear -> ILLEG->DUMMY" explanation is refuted for
                // this case. What is left is the INSTRUCTION: something CpuND500 executes and the
                // B30 microcode rejects. The ND-5000 skill lists exactly this class of gap -
                // "two-byte opcode pages", A,PXBM, G,OPSTRD, ST,SAVF - decoded but unimplemented,
                // and all of which land in DUMMY.
                // READ IT THROUGH THE LANE THAT CAN TRANSLATE. First attempt used
                // _hwAtt.Cpu.Memory.Read(P + i) and printed 24 x "??" - every read threw. That was
                // the PROBE, not the machine: CpuND5000UC.Memory is MpmBackedMicroMemory, which takes
                // an address in the CPU's PHYSICAL/window space, and 0x08008255 is a LOGICAL
                // address that falls outside both the 8 MB window and the 64 KB local backing.
                // Recorded rather than deleted because "?? everywhere" reads like a machine fact.
                //
                // Both lanes load the IDENTICAL swapper image and park at the same guest PC, so the
                // opcode can be read on the macro lane, which has a translating dump. The park PC
                // is 0x08008255 on both; use the live one when it is the macro round, else that
                // constant so the line still prints on the microword round.
                if (_att?.Cpu != null)
                {
                    uint parkP = _att.Cpu.regs.PC != 0 ? (uint)_att.Cpu.regs.PC : 0x08008255u;
                    TestContext.Out.WriteLine($"----- guest code at the park PC 0x{parkP:X8} ({tag}) -----");
                    try { TestContext.Out.WriteLine(_att.Cpu.DumpCodeBytesOctal(parkP, 0x30)); }
                    catch (Exception ex) { TestContext.Out.WriteLine($"  (dump failed: {ex.Message})"); }
                }

                // pcb_pia - PRIVILEGED INSTRUCTIONS ALLOWED. [task #5, 2026-09-07]
                //
                // run485 parked the microword round at mpc=0o103, which MICRO-5800-B30.LABE
                // names DUMMY - the ILLEGAL-INSTRUCTION dead end (0o100 TRAP, 0o101 NOTHING,
                // 0o102 FATAL, 0o103 DUMMY). The ND-5000 microcode skill records the cause
                // verbatim: privileged instructions check PIA = macrostatus bit 1, and
                // "PIA clear -> ILLEG->DUMMY hang". PIA is sourced from pcb_pia at PCB offset
                // 0xC8 (MmsUnit.PcbPiaOffset, bit 0).
                //
                // The STANDALONE tests seed it by hand - SeedDomainInfoTablePia(mem, domain: 0)
                // "PIA, else privileged dctsb traps". On the LIVE lane SINTRAN must supply it
                // and nothing has ever checked that it does.
                //
                // Read straight out of the 5MPM rather than through a CPU accessor, so the
                // SAME line prints on BOTH rounds and they can be compared - which is the whole
                // point, since the macro lane does not hang here. The address is the one
                // CpuND5000UC.cs cites itself for the working case: "the real DIT on the process
                // segment (ram 0x4940C8 = 1)", i.e. DITBASE 0x00074000 + PCB offset 0xC8 in
                // ND-100 machine terms. Domain 0 is KDOM, PCB stride 256.
                uint ditNd100 = MpmStart + 0x00074000u;
                var pia = new StringBuilder($"----- pcb_pia ({tag}) DIT@ND-100 0x{ditNd100:X8} (nd500phys 0x00074000), PCB stride 256:");
                for (uint dom = 0; dom < 3; dom++)
                {
                    uint at = ditNd100 + dom * 256u + 0xC8u;
                    byte v = _octobus.DeviceRAM.Read(at);
                    pia.Append($"  dom{dom}@0x{at:X8}=0x{v:X2}{((v & 0x01) != 0 ? " PIA-SET" : " PIA-CLEAR")}");
                }
                TestContext.Out.WriteLine(pia.ToString() + " -----");

                    // RE-HOMED 2026-09-07: this block first went inside `if (_att?.Cpu != null)`,
                    // and _att is null by construction on the hardware round - so a probe written
                    // SPECIFICALLY to compare the two rounds could not print on the one that
                    // matters. FOURTH time this same guard swallowed a diagnostic tonight (station
                    // reports, RAM-watch report location, bridge MON log, this). It now hangs off
                    // _octobus.DeviceRAM only, which exists on both rounds.
                    var fsb = new StringBuilder(
                        $"----- 5MPM SCAN ({tag}) for \"{mpmNeedle}\" over [0x{MpmStart:X8},0x{MpmStart + MpmSize:X8}): {found.Count} hit(s) -----");
                    for (int i = 0; i < found.Count; i++)
                        fsb.Append($" 0x{found[i]:X8}(nd500phys 0x{found[i] - MpmStart:X6})");
                    TestContext.Out.WriteLine(fsb.ToString());

                    // The exact cell SINTRAN dereferences, and its neighbourhood, as raw bytes.
                    var dsb = new StringBuilder($"----- 5MPM @0x0042D000 ({tag}) 32 bytes: ");
                    for (uint i = 0; i < 32; i++) dsb.Append($"{_octobus.DeviceRAM.Read(0x0042D000u + i):X2} ");
                    TestContext.Out.WriteLine(dsb.ToString() + "-----");

                    // THE ADDRESS SINTRAN STARTED FROM. 0o126133 does `LDD ,X 44`, so message
                    // words 0o44/0o45 hold the ND-500 address of the descriptor; everything after
                    // that is derived from it. Printing the message words themselves turns the
                    // rest of the chain from a derivation into a reading. Words 0o40..0o57 cover
                    // 0o44/0o45 and their neighbours; the message base is what the servicer
                    // reports (0x00428E30 for X5CPU=1), not a computed one.
                    uint msgBase = 0x00428E30u;
                    var msb = new StringBuilder($"----- 5MPM message @0x{msgBase:X8} words 0o40..0o57 ({tag}): ");
                    for (uint w = 32 /*0o40*/; w <= 47 /*0o57*/; w++)
                    {
                        uint b = msgBase + w * 2u;
                        msb.Append($"{Convert.ToString(w, 8)}o=0x{(_octobus.DeviceRAM.Read(b) << 8) | _octobus.DeviceRAM.Read(b + 1):X4} ");
                    }
                    TestContext.Out.WriteLine(msb.ToString() + "-----");

                    // THE PHYSICAL SEGMENT TABLE, AGAIN, AT THE END OF THE RUN.
                    //
                    // WHY A SECOND DUMP (B12, 2026-09-07). The existing dump is taken right after
                    // START-SWAPPER, which is BEFORE place-domain and run, and it reports
                    // "5 mapped, 59 ZERO". `list-active-segments` then says the program uses
                    // Phys seg 13B for its instructions and 14B for its data, with the process
                    // segment at 12B - and 10, 11, 12 are all among those 59 zeros. If they are
                    // STILL zero here, SINTRAN has no mapping for the pages it must read to
                    // service a monitor call, its translation of the descriptor address falls
                    // through to physical ~0, and "SEGMENT NOT MODIFIABLE" (1053B) is a correct
                    // diagnosis of a real defect rather than a puzzle.
                    //
                    // The early dump ALONE cannot say that: the entries could legitimately be
                    // filled in later by place-domain. One dump at each end is the difference
                    // between a lead and a measurement.
                    // THE OBJECT-LEVEL RAM WATCH RESULT, IN THE SHARED DUMP - ON BOTH ROUNDS.
                    //
                    // It was only ever reported inside ShortBringup_..., so on the FULL ladder the
                    // watch armed, recorded, and printed nothing - the same shape as taxonomy #27
                    // (a report that never runs looks exactly like an instrument that never fired).
                    // Then it lived inside the `_att?.Cpu != null` block below, which is the MACRO
                    // round's CPU: on the microword round (run664, watch on X5SEM) it armed,
                    // recorded, and printed nothing again - taxonomy #31/#33, a round-specific
                    // guard swallowing a diagnostic. This watch is the one that sees BOTH ports and
                    // carries a stack trace, so it is the one that has to be visible on every bed.
                    var ramWatch = _watchRam?.WatchWriteLog;
                    TestContext.Out.WriteLine(
                        $"----- RAM-OBJECT writers of the watched cell, ALL PORTS ({tag}): {ramWatch?.Count ?? 0} -----");
                    if (ramWatch != null)
                        for (int ri = 0; ri < ramWatch.Count; ri++)
                        {
                            TestContext.Out.WriteLine($"--- ram writer #{ri + 1} ---");
                            TestContext.Out.WriteLine(ramWatch[ri]);
                        }

                    if (_att?.Cpu != null)
                    {
                        TestContext.Out.WriteLine($"----- physical segment table AT END OF RUN ({tag}) -----");
                        TestContext.Out.WriteLine(_att.Cpu.DumpPhysicalSegmentTable(64));

                    // (The object-level RAM watch report used to sit here, inside the
                    // `_att?.Cpu != null` gate - i.e. macro round only. Moved above the gate on
                    // 2026-09-08 after run664 armed it on the microword round and printed nothing.)

                    // THE PST AS RAW BYTES, so the ENTRY STRIDE is read rather than assumed.
                        // The decoded dump prints "PSN 1: mode=1 pfn=0xE6" either way: with 4-byte
                        // entries that is the word 0x400000E6, with 2-byte entries the halfword
                        // 0x40E6, and the decoded line cannot tell them apart. The next step is a
                        // write watch on the entry for PSN 13B/14B, and a watch armed on the wrong
                        // stride would read zero for a reason that has nothing to do with SINTRAN.
                        // PSTP is an ND-500 physical address; the ND-100 machine address adds the
                        // window base.
                        uint pstp = _att.Cpu.PSTP;
                        if (pstp != 0 && pstp < MpmSize)
                        {
                            var psb = new StringBuilder($"----- PST RAW ({tag}) PSTP=0x{pstp:X8} -> ND-100 0x{MpmStart + pstp:X8}, first 64 bytes: ");
                            for (uint i = 0; i < 64; i++)
                            {
                                if ((i & 3) == 0) psb.Append(' ');
                                psb.Append($"{_octobus.DeviceRAM.Read(MpmStart + pstp + i):X2}");
                            }
                            TestContext.Out.WriteLine(psb.ToString() + " -----");
                            TestContext.Out.WriteLine(
                                $"----- PST entry candidates for PSN 12B/13B/14B ({tag}): "
                                + $"word-stride 0x{MpmStart + pstp + 10 * 4:X8}/0x{MpmStart + pstp + 11 * 4:X8}/0x{MpmStart + pstp + 12 * 4:X8}"
                                + $" | halfword-stride 0x{MpmStart + pstp + 10 * 2:X8}/0x{MpmStart + pstp + 11 * 2:X8}/0x{MpmStart + pstp + 12 * 2:X8} -----");
                        }
                    }

                    // THE ONE COMPARISON THE WHOLE CHAIN COMES DOWN TO: where does the ND-500
                    // LOGICAL address SINTRAN was given actually live?
                    //
                    // SINTRAN reads message word 0o44 = 0x08001474, adds 4 for the pointer half of
                    // the [Length:4][Pointer:4] descriptor, and dereferences it at ND-500 physical
                    // 0xD000 (ND-100 0x0042D000), where it finds zero. The program's own
                    // descriptors are well formed - the one before "LEDINIT-A:INIT" holds
                    // 0x0800824B, and 0x0800824B AND 0x7FF equals 0x7F9A4B AND 0x7FF, so it maps
                    // page-correctly onto where the string really is.
                    //
                    // So either SINTRAN's translation is wrong, or the descriptor genuinely is at
                    // 0xD000 and empty. Ask the CPU to translate the same logical addresses and
                    // print what is in the 5MPM there. Translating through the CPU is the only
                    // answer that is not another derivation from ADRZERO.
                    if (_att?.Cpu != null)
                    {
                        uint[] probe = { 0x08001474u, 0x08001478u, 0x0800152Cu, 0x0800146Cu, 0x0800147Cu, 0x08001484u };
                        for (int i = 0; i < probe.Length; i++)
                        {
                            var tsb = new StringBuilder($"----- ND-500 logical 0x{probe[i]:X8} ({tag}): ");
                            if (_att.Cpu.TryTranslateDataForInspection(probe[i], out uint pa))
                            {
                                tsb.Append($"-> nd500phys 0x{pa:X8} = ND-100 0x{MpmStart + pa:X8}");
                                if (pa < MpmSize)
                                {
                                    tsb.Append("  bytes:");
                                    for (uint k = 0; k < 12; k++)
                                        tsb.Append($" {_octobus.DeviceRAM.Read(MpmStart + pa + k):X2}");
                                }
                                else tsb.Append("  (outside the 5MPM window)");
                            }
                            else tsb.Append("-> NOT MAPPED by the CPU");
                            TestContext.Out.WriteLine(tsb.ToString() + " -----");
                        }
                    }

                    // And the descriptor AS THE PROGRAM BUILT IT, around each scan hit: 24 bytes
                    // before the string is where a [Length:4][Pointer:4] pair would sit.
                    for (int h = 0; h < found.Count && h < 3; h++)
                    {
                        uint at = found[h] >= 24 ? found[h] - 24 : found[h];
                        var hsb = new StringBuilder($"----- 5MPM around hit 0x{found[h]:X8} ({tag}) from 0x{at:X8}: ");
                        for (uint i = 0; i < 48; i++) hsb.Append($"{_octobus.DeviceRAM.Read(at + i):X2} ");
                        TestContext.Out.WriteLine(hsb.ToString() + "-----");
                    }
                }

                // Rank the writers by count without LINQ (project rule). Small dictionary, so a
                // straight selection of the top N is cheaper than sorting the whole thing.
                TestContext.Out.WriteLine(
                    $"----- 5MPM WRITER HISTOGRAM ({tag}): {writers.Count} distinct (pc,pil) sites -----");
                var wkeys = new uint[writers.Count];
                writers.Keys.CopyTo(wkeys, 0);
                int shown = 0, tallied = 0;
                for (int i = 0; i < wkeys.Length; i++) tallied += writers[wkeys[i]];
                while (shown < 15 && shown < wkeys.Length)
                {
                    int best = -1;
                    for (int i = 0; i < wkeys.Length; i++)
                    {
                        if (wkeys[i] == uint.MaxValue) continue;
                        if (best < 0 || writers[wkeys[i]] > writers[wkeys[best]]) best = i;
                    }
                    if (best < 0) break;
                    uint k = wkeys[best];
                    TestContext.Out.WriteLine(
                        $"  writer pc={Convert.ToString(k & 0xFFFFu, 8)}B pil={(k >> 16) & 0xFu}"
                        + $" thr={(k >> 20) & 0xFFu}  writes={writers[k]}");
                    wkeys[best] = uint.MaxValue;
                    shown++;
                }
                // DENOMINATOR: the histogram must account for EVERY logged write. If these two
                // disagree the histogram is lying and no conclusion drawn from it is safe.
                TestContext.Out.WriteLine(
                    $"  histogram total={tallied} log total={wl.Count} "
                    + (tallied == wl.Count ? "[consistent]" : "[MISMATCH - do not trust]"));
                // THE CALLER HISTOGRAM - this is the one that answers "which loop is spinning".
                // The writer histogram above names the CALLEE, and when the callee is a shared
                // helper (GETC5PROC has nine call sites) that is a correct answer to the wrong
                // question. L is the return address a JPL left behind, so it names the caller
                // with no listing-to-linked offset arithmetic anywhere.
                TestContext.Out.WriteLine(
                    $"----- 5MPM CALLER HISTOGRAM ({tag}): {callers.Count} distinct L values -----");
                var ckeys = new ushort[callers.Count];
                callers.Keys.CopyTo(ckeys, 0);
                int cshown = 0, ctallied = 0;
                for (int i = 0; i < ckeys.Length; i++) ctallied += callers[ckeys[i]];
                bool[] ctaken = new bool[ckeys.Length];
                while (cshown < 15 && cshown < ckeys.Length)
                {
                    int best = -1;
                    for (int i = 0; i < ckeys.Length; i++)
                    {
                        if (ctaken[i]) continue;
                        if (best < 0 || callers[ckeys[i]] > callers[ckeys[best]]) best = i;
                    }
                    if (best < 0) break;
                    TestContext.Out.WriteLine(
                        $"  caller L={Convert.ToString(ckeys[best], 8)}B  writes={callers[ckeys[best]]}");
                    ctaken[best] = true;
                    cshown++;
                }
                TestContext.Out.WriteLine(
                    $"  caller histogram total={ctallied} log total={wl.Count} "
                    + (ctallied == wl.Count ? "[consistent]" : "[MISMATCH - do not trust]"));

                // A SATURATED log is self-consistent, so the line above cannot catch it. Say it
                // separately: a log that stopped at its cap describes a PREFIX of the run, and
                // any absence read out of it is an absence from the prefix, not from the run.
                int wlCap = _octobus!.WriteLogCap > 0 ? _octobus.WriteLogCap : 1000000;
                TestContext.Out.WriteLine(wl.Count >= wlCap
                    ? $"  *** WRITE LOG SATURATED at its {wlCap} cap - this is a PREFIX of the "
                      + "run. Absence of a write here is NOT absence in the run. ***"
                    : $"  write log did NOT saturate ({wl.Count} of {wlCap}) - it covers the whole run.");
                TestContext.Out.WriteLine(
                    $"----- writes-only log ({tag}) total={wl.Count} mailbox-nbhd[0x428000..0x42D000)={mbWrites} N5STA=1-in-nbhd={staOneWrites} -----");
                // Console the mailbox-neighbourhood writes in issue order (small set).
                for (int i = 0; i < wl.Count; i++)
                {
                    uint a = wl[i].Addr;
                    if (a >= 0x00428000 && a < 0x0042D000)
                        TestContext.Out.WriteLine($"  MBW 0x{a:X8}=0x{wl[i].Val:X4}");
                }

                // ----------------------------------------------------------------------------
                // CONTEXT BLOCK AREA REPORT: who fills the process register blocks? [T4 / 262]
                //
                // Measured state this exists to explain: the domain's context block at
                // CTXBASE+0x200 holds P and NOTHING else, while the swapper's at CTXBASE+0x100 is
                // fully populated (B/R/I1/PS all set). And the whole copy family in the same run -
                // 40 transfers, CACHE + 27 PHYSWR + 12 PHYSRD - touches ND-500 physical 0x00..0xC7
                // and the 256-byte block at 0, nowhere near CTXBASE. So either SINTRAN writes
                // these blocks DIRECTLY through the 5MPM window, or nobody writes them at all,
                // and the copy-family trace cannot tell those apart.
                //
                // This log can. It is unfiltered over [WriteLogFilterLo..WriteLogFilterHi) =
                // [0x420000..0x460000), it did not saturate, and CTXBASE (0x2A000 on this machine)
                // maps to 0x44A000 - inside that window. The window and the saturation state are
                // printed with the result, so an EMPTY report here can be read as "nobody wrote
                // it" rather than "the instrument could not see it" - the two look identical
                // otherwise, and that is exactly the failure this project keeps paying for.
                uint ctxAreaNd500 = St?.LoadedContextBlockBase ?? 0;
                // Resolve through the SAME base the copy path uses (IServicerHost.Nd500AddressBase
                // == the MPM window start), never a hardcoded 0x420000 - if ADRZERO ever moves,
                // a constant here would silently report the wrong neighbourhood.
                uint ctxAreaBase = St != null ? ((IServicerHost)St).Nd500AddressBase : 0u;
                uint ctxAreaLo = ctxAreaBase + ctxAreaNd500;
                uint ctxAreaHi = ctxAreaLo + 0x400u;    // the area plus four 256-byte blocks
                int ctxHits = 0;
                for (int i = 0; i < wl.Count; i++)
                    if (ctxAreaNd500 != 0 && wl[i].Addr >= ctxAreaLo && wl[i].Addr < ctxAreaHi)
                        ctxHits++;

                TestContext.Out.WriteLine(
                    $"----- CONTEXT BLOCK AREA writers ({tag}) CTXBASE=0x{ctxAreaNd500:X8}"
                    + $" -> ND-100 [0x{ctxAreaLo:X8}..0x{ctxAreaHi:X8}) writes={ctxHits}"
                    + $" | log window [0x{_octobus!.WriteLogFilterLo:X8}..0x{_octobus.WriteLogFilterHi:X8})"
                    + $" | log {(wl.Count >= wlCap ? "SATURATED - absence proves nothing" : "complete")} -----");
                if (ctxAreaNd500 == 0)
                {
                    TestContext.Out.WriteLine(
                        "  CTXBASE IS ZERO - the control-store OFFSET(0o20) cell was never patched, "
                        + "so this report has no address to watch. That is why it is empty.");
                }
                else if (ctxAreaLo < _octobus.WriteLogFilterLo || ctxAreaHi > _octobus.WriteLogFilterHi)
                {
                    TestContext.Out.WriteLine(
                        "  *** THE CONTEXT BLOCK AREA IS OUTSIDE THE CAPTURE WINDOW. This report "
                        + "is about the FILTER, not about the machine. Widen the filter. ***");
                }
                else if (ctxHits == 0)
                {
                    TestContext.Out.WriteLine(
                        "  NOTHING WROTE ANY CONTEXT BLOCK IN THIS RUN, and the window covers them "
                        + "- so the blocks are filled by neither SINTRAN nor the copy family.");
                }
                else
                {
                    for (int i = 0; i < wl.Count; i++)
                    {
                        if (wl[i].Addr < ctxAreaLo || wl[i].Addr >= ctxAreaHi)
                            continue;
                        // Same packing as the cell writer report: Ctx = PC | PIL shifted left 16
                        // | thread tag shifted left 20. PIL is 4 bits; masking it with 0xFF eats
                        // the thread's low nibble and prints impossible levels.
                        uint ctx = wl[i].Ctx;
                        ushort pc = (ushort)(ctx & 0xFFFF);
                        int pil = (int)((ctx >> 16) & 0xF);
                        int thr = (int)((ctx >> 20) & 0xFF);
                        uint rel = wl[i].Addr - ctxAreaLo;
                        // Name the BLOCK and the FIELD, not just the address - "+0x08 of block 1"
                        // is the answer to T4's question; a bare address is not.
                        TestContext.Out.WriteLine(
                            $"  CTXW #{i} @0x{wl[i].Addr:X8} block={rel >> 8} off=0x{rel & 0xFF:X2}"
                            + $" =0x{wl[i].Val:X4}  PC=0o{Convert.ToString(pc, 8)}"
                            + $"  PIL={pil}  thread={thr}"
                            + $"  L=0o{Convert.ToString(wl[i].Lret, 8)}");
                    }
                    TestContext.Out.WriteLine(
                        "  (PC names a neighbourhood, not the storing instruction - corroborate with L)");
                }

                // ----------------------------------------------------------------------------
                // CELL WRITER REPORT: name every writer of ONE cell, in issue order.
                //
                // Why this exists (measured 2026-08-30, standoff section 73): the cell LNEWSWAP
                // tests for 3SWMESS - SWPINFO + MICFU word 6 = 0x428E3C - is written 314 times in
                // a place-domain run. 313 of those writes are ZERO and exactly ONE is 0x0005, and
                // that one is the LAST write of the run. Neither KNOWN stamper produced it:
                // 0o104024's routine is never entered (hits=0) and 0o062700 writes a resident
                // record at 0x438A30, outside this window. So a third site writes it, and the
                // (Addr,Val) pair the log printed could not name it.
                //
                // The capture ALREADY held the answer - Ctx = PC | PIL shifted left 16 | thread
                // tag, and Lret = the L register - the console dump simply discarded both.
                //
                // Print the PC and the THREAD TAG together, never the PC alone: a PC names a
                // routine but cannot say the write came from it, and a thread id proves two
                // writers touched a frame but cannot name either. Only the PAIR settles it. On
                // 2026-08-29 the PC alone put a READ-only poll loop at the head of a write log
                // with 166,430 writes against it - see NDBusOctobus.WritingThreadTag's remarks.
                uint cellWatch = 0x00428E3C;
                string cellEnv = Environment.GetEnvironmentVariable("RETROCORE_ND5000_CELLWATCH");
                if (!string.IsNullOrWhiteSpace(cellEnv))
                    cellWatch = Convert.ToUInt32(cellEnv.Trim().Replace("0x", string.Empty), 16);

                // MATCH THE FIELD, NOT THE ADDRESS.
                //
                // A 16-bit field can be written as ONE word write at the even address, or as BYTE
                // writes to either half. An exact-address match sees only the first kind, and
                // nothing in the output hints at the gap.
                //
                // Measured 2026-08-30, and it invalidated three sections of the standoff: watching
                // 0x428E3C alone reported "314 writes, 313 zeros, exactly one 0x0005" - while 11
                // MORE settings of that same MICFU field arrived as byte writes to 0x428E3D and
                // were never counted. The 16-bit writes were mostly ZEROING; the byte writes
                // carried the actual function codes. The split was even stable across two
                // independent runs, so REPRODUCIBILITY CONFIRMED THE WRONG NUMBER TWICE.
                uint cellWord = cellWatch & ~1u;
                int cellHits = 0;
                for (int i = 0; i < wl.Count; i++)
                    if ((wl[i].Addr & ~1u) == cellWord)
                        cellHits++;

                TestContext.Out.WriteLine(
                    $"----- cell writer report ({tag}) field=0x{cellWord:X8}..0x{cellWord + 1:X8}"
                    + $" writes={cellHits} (BOTH halves - see the field-vs-address note) -----");
                // THE PC IS NOT GUARANTEED TO BE THE STORING INSTRUCTION. Measured 2026-08-30 on
                // the octobus-boot tag: both writes reported PC=0o60716, which disassembles as
                // `JMP 12` - a jump, not a store. So DiagCurrentPC is sampled at a point that does
                // not line up with the write, and the PC names a NEIGHBOURHOOD, not an instruction.
                // Resolve it to a routine and corroborate with L (the return address) before
                // naming a writer; do not quote the PC as the store site.
                TestContext.Out.WriteLine(
                    "  (PC names a neighbourhood, not the storing instruction - corroborate with L)");
                if (cellHits == 0)
                {
                    // Say WHY an empty report is empty. A saturated or mis-windowed log produces
                    // the same emptiness as a cell nothing ever wrote, and those mean opposite
                    // things (taxonomy: a measurement that cannot distinguish the two lies).
                    TestContext.Out.WriteLine(
                        "  NO WRITES TO THIS CELL IN THE LOG. Check the capture window covers it "
                        + $"[0x{_octobus!.WriteLogFilterLo:X8}..0x{_octobus.WriteLogFilterHi:X8}) "
                        + "before reading this as 'the machine never wrote it'.");
                }
                else
                {
                    for (int i = 0; i < wl.Count; i++)
                    {
                        if ((wl[i].Addr & ~1u) != cellWord)
                            continue;
                        // FIELD LAYOUT - the two upper fields OVERLAP and must not be read as
                        // separate bytes. Nd100WriteContext packs PC | PIL shifted left 16, and
                        // WritingThreadTag ORs the thread id shifted left 20. PIL is only ever
                        // 0..15, so it occupies bits 16..19 and the thread id takes bits 20..27.
                        // Masking PIL with 0xFF swallows the thread's low nibble and reports
                        // impossible levels - measured PIL=240 on the first outing, which is
                        // really PIL=0 with thread id 15.
                        uint ctx = wl[i].Ctx;
                        ushort pc = (ushort)(ctx & 0xFFFF);
                        int pil = (int)((ctx >> 16) & 0xF);
                        int thr = (int)((ctx >> 20) & 0xFF);
                        // Say WHICH HALF each write touched. A byte-vs-word split must never
                        // again be readable as one clean series of word writes.
                        string half = wl[i].Addr == cellWord ? "word/lo" : "BYTE-hi";
                        TestContext.Out.WriteLine(
                            $"  CELLW #{i} @0x{wl[i].Addr:X8} [{half}] =0x{wl[i].Val:X4}"
                            + $"  PC=0o{Convert.ToString(pc, 8)}"
                            + $"  PIL={pil}  thread={thr}"
                            + $"  L=0o{Convert.ToString(wl[i].Lret, 8)}");
                    }
                }
            }
            try
            {
                string dir = Path.GetDirectoryName(WorkingImagePath)!;
                File.WriteAllText(Path.Combine(dir, $"sintran-octobus-capture-{tag}.txt"), text);
                File.WriteAllText(Path.Combine(dir, $"sintran-octobus-frames-{tag}.txt"),
                    $"@nd-500 at cpos {nd500Pos}\n\n{frames}");
                File.WriteAllText(Path.Combine(dir, $"sintran-octobus-mpm-access-{tag}.txt"), accSb.ToString());
                File.WriteAllText(Path.Combine(dir, $"sintran-octobus-mpm-writes-{tag}.txt"), wlSb.ToString());
                TestContext.Out.WriteLine($"(transcript + frame trace + MPM access + writes-only trace written to {dir})");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"(could not write transcript file: {ex.Message})");
            }
        }
    }
}
