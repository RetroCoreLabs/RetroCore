//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100SintranNd5000MicrowordBootProbeTests.cs
// PURPOSE: Empirical steps of "run cpu-stat on the booted machine on BOTH CPUs,
//          starting with the microword one" (Ronny 2026-08-10).
//
//   The functional-CpuND500 octobus boot harness parks (PC frozen, servicer
//   answers the swapper inline) - it does not EXECUTE ND-500 code, so no user
//   program can run there yet. The microword CpuND5000UC DOES execute real
//   microcode, so we bring it up in the booted machine first.
//
//   MILESTONE 1  (Build(startRunThread:false)) - boot survives with the microword
//                CPU attached PARKED. GREEN: reaches "SINTRAN III RUNNING", CPU at
//                microcode IDLE (Mpc=0o24670).
//   MILESTONE 2  (parked, drive @nd-500) - FINDING: a parked CPU never ticks; the
//                octobus Clock mailbox servicing does not drive the microword
//                microcode, so @nd-500 reports "ND-5000 timeout: ... Microprogram
//                has stopped". The run thread must be ON to execute.
//   MILESTONE 3  (Build(startRunThread:true), drive @nd-500) - turn the run thread
//                ON so the CPU actually ticks its IDLE poll, and see whether the
//                ACCP CS-load + STARTMIC + activation drives it forward (P leaves
//                IDLE) or it faults (comm block unconfigured) / stays idle.
//
//   Device set + boot drive mirror the functional harness so the ONLY variable
//   under test is the CPU kind + run-thread mode. NEW fixture (not an edit to the
//   2599-line functional harness) so the green functional boot cannot regress.
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test Emulated.Tests --filter "FullyQualifiedName~Nd100SintranNd5000MicrowordBootProbeTests"
//
// Needs the 75 MB SINTRAN-L pack (copied to a writable temp) and the real
// MICRO-5800-B30.DATA control store (LINKED into MC\ by the csproj). Missing
// either -> the test is Ignored, not failed.
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine; // MachineEnvironment
using RetroCore.Buses.NDBus;   // NDBusOctobus
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;               // Numeric, Logger
using RetroCore.Machines.ND100; // ND100Machine, Nd5000CpuKind, INd5000CpuAttachment
using NUnit.Framework;
using CpuND5000UC = RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    [TestFixture]
    [NonParallelizable] // boots a full machine on wall-clock-paced RTC; parallel runs starve the timing
    [Explicit("Long-running full-system boot: boots SINTRAN III L with the MICROWORD ND-5000 CPU attached")]
    public class Nd100SintranNd5000MicrowordBootProbeTests
    {
        // Same SINTRAN pack the functional harness uses (read-only originals).
        private static readonly string[] SourceImageCandidates =
        {
            @"F:\ND\SINTRAN-L - 2026\HDD\BIGDISK0-L.IMG",
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Ronny-NDInsight\b2585abf-9e77-4b2e-ba0f-0063296fc872\scratchpad\BIGDISK0-L.IMG",
        };

        // Writable working copy in this fixture's OWN temp dir (never the originals - SINTRAN writes).
        private static readonly string WorkingImagePath =
            Path.Combine(Path.GetTempPath(), "retrocore-nd5000-microword-boot", "BIGDISK0-L.IMG");

        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 8u * 1024u * 1024u;
        private const int IdleAddress = 0x29B8;   // microcode IDLE loop entry (octal 024670)
        private const int BatchCycles = 200_000;
        // Post-start-swapper observe window (2026-08-18): bounded pumps to watch the swapper's MON
        // round-trip through real SINTRAN instead of the old 3000-pump prompt wait that ran 2h. Breaks
        // early the instant one full round-trip completes (bridge.Restarts>0). Tunable up if the swapper
        // needs more init before its first MON.
        private const int PostStartSwapperPumps = 40;  // RESUME-PAST-ANNOUNCE verify (2026-08-21, capped 200->40): with the octobus resume fix the swapper RUNS after the announce, so each observe pump does real ~3s work; 40 pumps is plenty to see P advance past the announce (the resume verdict) without a 20-min+ observe. Breaks early on a second round-trip.
        private const char ESC = (char)0x1B;

        // LIVE-STREAM LOG (2026-08-21): NUnit buffers TestContext.Out until the test COMPLETES, so a
        // long boot is a black box while it runs. LiveLog appends+flushes every line to a fixed file
        // the moment it is written, so progress can be watched from outside the test host in real time.
        // Fixed path (overwritten each run) so an external reader always knows where to look.
        private static readonly string LiveLogPath =
            Path.Combine(Path.GetTempPath(), "retrocore-nd5000-microword-boot", "boot-live.log");
        private static void LiveLog(string line)
        {
            // Mirror to the buffered NUnit sink (so the full test result still carries everything)...
            TestContext.Out.WriteLine(line);
            // ...and stream it to disk immediately with a flush, for live external tailing.
            try
            {
                var dir = Path.GetDirectoryName(LiveLogPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(LiveLogPath, line + System.Environment.NewLine);
            }
            catch { /* never let a diagnostic write fail the test */ }
        }

        private ND100Machine _machine = null!;
        private NDBusOctobus _octobus = null!;
        private CpuND5000UC _cpu = null!;
        private INd5000CpuAttachment _att = null!;

        private string _img = null!;
        private string _csPath = null!;

        /// <summary>Path to MICRO-5800-B30.LABE, or a path that does not exist. Optional - a
        /// microword trace works without it, only losing the label names.</summary>
        private string _labePath = null!;

        /// <summary>The .LABE path when it is actually there, else null - which is what
        /// MicroStateTrace expects for "no labels available".</summary>
        private string? MicrocodeLabelPathOrNull()
            => (_labePath != null && File.Exists(_labePath)) ? _labePath : null;

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private int _bootAddress;
        private bool _pumpedOnce;

        private static string? EnsureWorkingCopy()
        {
            string? source = null;
            // Optional override: boot a SPECIFIC pack (e.g. the SEMICS/TPE combined pack
            // BIGDISK0-L-SEMICS.IMG) without editing the candidate list. Used by the TPE oracle
            // drive so the default probes keep booting the plain L pack. [TPE oracle 2026-08-22]
            string? envImg = Environment.GetEnvironmentVariable("ND5000_BOOT_IMAGE");
            if (!string.IsNullOrEmpty(envImg) && File.Exists(envImg)) source = envImg;
            if (source == null)
                for (int i = 0; i < SourceImageCandidates.Length; i++)
                    if (File.Exists(SourceImageCandidates[i])) { source = SourceImageCandidates[i]; break; }
            if (source == null)
                return null;

            Directory.CreateDirectory(Path.GetDirectoryName(WorkingImagePath)!);
            File.Copy(source, WorkingImagePath, overwrite: true); // virgin pack every run
            return WorkingImagePath;
        }

        [SetUp]
        public void Setup()
        {
            string? img = EnsureWorkingCopy();
            if (img == null)
                Assert.Ignore("SINTRAN pack BIGDISK0-L.IMG not found in any source location - skipping.");
            _img = img!;

            _csPath = RetroCore.Testing.TestDataFiles.Require("Nd5000Microcode", "MICRO-5800-B30.DATA");
            if (!File.Exists(_csPath))
                Assert.Ignore("MICRO-5800-B30.DATA control store not found next to the test - skipping.");

            // The microprogram cross-reference sits next to the control store when the csproj links
            // it in. Optional: without it a microword trace still records addresses, it just loses
            // the label names that make the trace readable as a story.
            _labePath = Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.LABE");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            // A microword-CPU throw on a background run thread must still leave a breadcrumb rather
            // than a silent host death (milestone 3 runs the CPU on its own thread).
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Exception? ex = e.ExceptionObject as Exception;
                try
                {
                    string crash = Path.Combine(Path.GetDirectoryName(WorkingImagePath)!, "microword-boot-crash.txt");
                    File.AppendAllText(crash,
                        $"[UNHANDLED {ex?.GetType().Name}] {ex?.Message}\r\n{ex?.StackTrace}\r\n" +
                        $"micro Mpc=0o{(_cpu != null ? Convert.ToString(_cpu.State.Mpc, 8) : "?")} " +
                        $"P=0x{(_cpu != null ? _cpu.Regs.P : 0):X8}\r\n");
                }
                catch { }
            };

            lock (_consoleLock) _console.Clear();
            _pumpedOnce = false;
        }

        /// <summary>
        /// Build the full ND-100 machine with the MICROWORD ND-5000 CPU attached, mount the pack and
        /// load the boot sector. <paramref name="startRunThread"/> is the whole variable under test:
        /// false = CPU parked (milestones 1-2), true = CPU ticks its own run thread (milestone 3).
        /// </summary>
        private void Build(bool startRunThread)
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("SMD", 0);   // -> controller bd0
            _machine.CreateAndRegisterDevice("HD", 0);
            _octobus = (NDBusOctobus)_machine.CreateAndRegisterDevice("ND5000", 0);
            // TARGETED PORT-A (ND-100 side) WRITE CAPTURE [2026-08-18 leaf-table-vs-code 0x96-page skew].
            // Decisive: the seg-1 leaf page table (page 0xE6) says code frames are 0x53.. but the code
            // bytes actually landed at pages 0xE9.. (ADRZERO confirmed = 0x420000, NOT the cause). This
            // write-only capture (independent of TraceMpmWrites, so no read-poll slowdown) records exactly
            // what SINTRAN/ND-500-MON writes into: the seg-1 leaf table page (ram 0x493000), the PST page
            // (0x45A000), the page the table POINTS at (0x53 = ram 0x449800), and the code region the code
            // actually LANDED in (0x494800..). Window 0x449000..0x49E000 covers all four. This tells us
            // whether ND-500-MON WRITES 0x53 into the leaf table (build) or copies a pre-linked value
            // (relocation-not-applied), and what physical base it targets for the code copy.
            _octobus.PortAWriteCaptureEnabled = true;
            // Window = the page-table pages (0xE6..0xE8 = ram 0x493000..0x494800) + the code pages
            // (0xE9..0xEF). NON-ZERO ONLY so the page-zeroing pass (which drowned the earlier capture and
            // ate the 500k budget before the real fills) is skipped - we keep only the PFN-table fill
            // writes and the code content, revealing exactly what PFN values ND-500-MON writes into the
            // seg-1 leaf table (page 0xE6). [2026-08-18]
            _octobus.PortACaptureLo = 0x493000u;
            _octobus.PortACaptureHi = 0x49E000u;
            _octobus.PortACaptureNonZeroOnly = true;
            // ND-100-SIDE 5MPM WRITE LOG (2026-08-17 swapper code-load hunt): the octobus carries only
            // commands/mailbox doorbells - the ND-500 CODE lives in the dual-port 5MPM shared RAM, written
            // by the ND-100 (SINTRAN) and read by the ND-500. The CPU-side WriteObserver only sees ND-500
            // writes, so it can NEVER see SINTRAN loading the swapper code. This never-evicted writes-only
            // log DOES capture ND-100->5MPM writes. The DEFAULT window (0x420000..0x42E000) is the mailbox
            // neighbourhood and EXCLUDES the swapper code pages, so widen it to cover segment-1's physical
            // pages 0x53..0x72 (view 0x29800..0x39800 = DeviceRAM 0x449800..0x459800). Then we can see
            // whether SINTRAN EVER writes code into the cells the page table maps for P=0x08000004 (page 0x53).
            // NOTE: an earlier attempt logged every ND-100 5MPM access via TraceMpmWrites to catch the
            // swapper code-load write, but that hooks the millions of mailbox READ-polls too and made the
            // boot far too slow. Replaced by a ZERO-OVERHEAD end-of-boot full-window non-zero SCAN (see the
            // diagnostics block below) - the final memory image shows WHERE the swapper code landed just as
            // well, without slowing the RTC-paced boot. [swapper code-load hunt 2026-08-17]
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("TERM", 7);

            _cpu = new CpuND5000UC();
            _cpu.Cs.LoadImage(_csPath);
            _cpu.State.Mpc = (ushort)IdleAddress;

            _att = _machine.AttachNd5000CpuOfKind(
                Nd5000CpuKind.Microword, _octobus, cpuNumber: 1,
                mpmStart: MpmStart, mpmSize: MpmSize,
                startRunThread: startRunThread, microwordCpu: _cpu,
                portBZeroBasedMpm: true); // booted SINTRAN uses ND-500 0-based mailbox pointers

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            byte[] data = File.ReadAllBytes(_img);
            bool mounted = _machine.AttachDeviceFile("BD0", _img, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount BIGDISK0-L on bd0: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            // Idle fast-forward (task #55) is enabled AFTER boot reaches RUNNING (in
            // DriveNd500AndCapture), not here - so the boot phase's own level-0 code is untouched.
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");
        }

        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
            _machine?.DetachAllNd5000Cpus();
            if (_machine != null)
            {
                try { _machine.StopCpu("test teardown"); }
                catch (Exception ex) { TestContext.Out.WriteLine($"----- TearDown: Stop() threw: {ex.GetType().Name}: {ex.Message} -----"); }
            }
            _att = null!;
            _octobus = null!;
            _cpu = null!;
            _machine = null!;
            _pumpedOnce = false;
            lock (_consoleLock) _console.Clear();
        }

        private void OnConsoleChar(int deviceId, char c) { lock (_consoleLock) _console.Append(c); }
        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        // Total Pump() batches executed this test - the DETERMINISTIC clock for the driver below.
        private long _totalPumps;

        // ND-100 PC HISTOGRAM (task #55, 2026-08-22, RULE #0b - decode the actual execution, don't
        // guess the spin cause). When non-null, every Pump samples the ND-100's live PC + interrupt
        // level AFTER the 200K-instr batch. Over a slow console command the spin loop dominates the
        // tally, so the top entries name the SINTRAN routine that burns the ~600M instrs. Key packs
        // level into the high bits: (PIL<<20)|(PC&0xFFFF).
        private System.Collections.Generic.Dictionary<uint, int> _pcHist;

        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;
            _machine.Run(pc, BatchCycles);
            _totalPumps++;
            if (_pcHist != null && _machine?.Dbg_Cpu != null)
            {
                var r = _machine.Dbg_Cpu.regs;
                uint key = ((uint)(r.PIL & 0xF) << 20) | (r.PC & 0xFFFF);
                _pcHist.TryGetValue(key, out int c);
                _pcHist[key] = c + 1;
            }
        }

        // Dump the top-N hottest (level, PC) samples and disable the histogram. Octal PC because all
        // ND-100/SINTRAN addresses are octal (the carve + LABE files are octal).
        private void DumpPcHistogram(string phase, int topN)
        {
            if (_pcHist == null) return;
            var items = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(_pcHist);
            items.Sort((a, b) => b.Value.CompareTo(a.Value));
            int total = 0;
            for (int i = 0; i < items.Count; i++) total += items[i].Value;
            LiveLog($"----- ND-100 PC HISTOGRAM [{phase}]: {total} samples, {items.Count} distinct (level,PC) -----");
            int n = items.Count < topN ? items.Count : topN;
            for (int i = 0; i < n; i++)
            {
                uint key = items[i].Key;
                int pil = (int)(key >> 20) & 0xF;
                uint p = key & 0xFFFF;
                double pct = total > 0 ? 100.0 * items[i].Value / total : 0;
                LiveLog($"   PIL={pil} PC={Convert.ToString((int)p, 8)}o ({p:X4}h)  hits={items[i].Value} ({pct:F1}%)");
            }
            _pcHist = null;
        }

        // PIL=1 LOOP DECODE (task #55, 2026-08-22, RULE #0b - decode the actual spin, don't sample it).
        // Prints the bounded full instruction trace (CpuND100.DiagInstrLog) as a UNIQUE-CONSECUTIVE
        // PC+OP+PIL list so a short poll loop hammered millions of times collapses to its body - the
        // handful of PCs it cycles through, and (from the register columns) the cell/device it polls.
        // Read the octal PCs 1:1 against the carved SINTRAN .asm. Also tallies how many of the traced
        // instructions ran at each PIL so we can see whether the spin is level-1 (device-wait) or not.
        // MICROWORD Mpc HISTOGRAM DUMP (task #55, 2026-08-22): print the top-N hottest microcode
        // addresses over the just-measured phase, in OCTAL (all microcode addresses are octal), so the
        // 694M-tick status spin resolves to the handful of microwords it cycles through. Those addresses
        // ARE what a microword idle-skip must detect (the SCAN_ACCP poll region, per the earlier Mpc=0o16564).
        // Disarms the histogram (sets it null) after dumping so later phases pay nothing.
        private void DumpMicrowordMpcHistogram(string phase, int topN)
        {
            var stn = _att?.Station;
            long[] hist = stn?.MicrowordMpcHist;
            if (hist == null) return;
            long total = 0;
            for (int i = 0; i < hist.Length; i++) total += hist[i];
            LiveLog($"----- MICROWORD Mpc HISTOGRAM [{phase}]: {total} ticks over {hist.Length} store slots -----");
            // Simple top-N selection without LINQ: repeatedly find the current max, then zero it.
            for (int n = 0; n < topN; n++)
            {
                long best = 0; int bestIdx = -1;
                for (int i = 0; i < hist.Length; i++)
                    if (hist[i] > best) { best = hist[i]; bestIdx = i; }
                if (bestIdx < 0 || best == 0) break;
                double pct = total > 0 ? 100.0 * best / total : 0;
                LiveLog($"   Mpc=0o{System.Convert.ToString(bestIdx, 8)} (0x{bestIdx:X4})  ticks={best} ({pct:F1}%)");
                hist[bestIdx] = 0; // consume so the next iteration finds the next-highest
            }
            stn.MicrowordMpcHist = null; // disarm
        }

        private void DumpInstrLoop(string phase)
        {
            var log = RetroCore.CPU.ND100.CpuND100.DiagInstrLog;
            LiveLog($"----- ND-100 INSTR-TRACE LOOP DECODE [{phase}]: {log.Count} instrs captured -----");
            if (log.Count == 0) return;
            // PIL distribution across the window.
            var pilCount = new int[16];
            for (int i = 0; i < log.Count; i++)
            {
                // each line begins "PC=<oct>o PIL=<n> ..." - pull the PIL digit(s) cheaply
                string s = log[i];
                int k = s.IndexOf("PIL=", System.StringComparison.Ordinal);
                if (k >= 0)
                {
                    int v = 0, j = k + 4;
                    while (j < s.Length && s[j] >= '0' && s[j] <= '9') { v = v * 10 + (s[j] - '0'); j++; }
                    if (v >= 0 && v < 16) pilCount[v]++;
                }
            }
            var pilSb = new System.Text.StringBuilder("   PIL distribution:");
            for (int i = 0; i < 16; i++) if (pilCount[i] > 0) pilSb.Append($" L{i}={pilCount[i]}");
            LiveLog(pilSb.ToString());
            // Unique-consecutive collapse: print each distinct line once with a repeat count, so the
            // loop body is a short block instead of 20000 near-identical rows. Cap the printed rows.
            string prev = null; long rep = 0; int printed = 0;
            for (int i = 0; i <= log.Count; i++)
            {
                string cur = i < log.Count ? log[i] : null;
                if (cur == prev) { rep++; continue; }
                if (prev != null && printed < 200)
                {
                    LiveLog(rep > 1 ? $"   (x{rep,-7}) {prev}" : $"            {prev}");
                    printed++;
                }
                prev = cur; rep = 1;
            }
        }

        // DETERMINISTIC driving (2026-08-11): bound by a fixed number of Pump() batches, NOT by
        // wall-clock. Each Pump runs exactly BatchCycles ND-100 instructions, and with the RTC in
        // deterministic (tick-based) mode under MachineEnvironment.Test, the emulation advances the
        // SAME amount per pump every run regardless of host speed. The old Stopwatch/Thread.Sleep
        // bound made the amount of emulation depend on wall-clock (a slower host - e.g. under
        // --blame-crash - ran fewer pumps), which is exactly what made the boot non-reproducible.
        // The success path returns as soon as the marker appears (a deterministic pump count), so
        // maxPumps is only the ceiling for the not-found case.
        private bool RunUntil(string marker, int maxPumps)
        {
            for (int i = 0; i < maxPumps; i++)
            {
                Pump();
                if (ConsoleText().Contains(marker)) return true;
            }
            return false;
        }

        private void RunFor(int pumps)
        {
            for (int i = 0; i < pumps; i++) Pump();
        }

        /// <summary>Pump until the ND-500/5000 monitor prompt reappears (command finished) OR a hard cap,
        /// logging the microword Mpc/uTicks every 25 pumps. Bounds the slow microword phase (each pump can
        /// cost ~3s of idle spin) so a stall cannot run for hours, and makes WHERE the microword sits
        /// visible in the live log instead of freezing silently. [#56 2026-08-23]</summary>
        private void PumpUntilPromptLogging(string phase, int cap)
        {
            int at = ConsoleLength();
            for (int i = 0; i < cap; i++)
            {
                Pump();
                if (i % 25 == 0)
                    LiveLog($"[{phase} pump {i}/{cap}] " + MicroStateLine(phase));
                string t = ConsoleText();
                if (t.Length > at && (t.IndexOf("ND-5000:", at, System.StringComparison.Ordinal) >= 0
                                      || t.IndexOf("N500:", at, System.StringComparison.Ordinal) >= 0))
                {
                    LiveLog($"[{phase}] prompt returned after {i + 1} pumps");
                    return;
                }
            }
            LiveLog($"[{phase}] CAP {cap} reached WITHOUT prompt - " + MicroStateLine(phase));
        }

        private void Type(string text, bool enter = true)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter) _machine.SerialDataOutput('\r');
        }

        private int RunUntilAny(int fromOffset, int maxPumps, params string[] markers)
        {
            for (int p = 0; p < maxPumps; p++)
            {
                Pump();
                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i])) return i;
                }
            }
            return -1;
        }

        /// <summary>Pump until ANY of <paramref name="markers"/> appears in NEW console output, or a hard
        /// cap, logging the microword state every 25 pumps. Same idea as PumpUntilPromptLogging but for
        /// arbitrary prompts (TPE's "TPE&gt;" / "Test system:"), so the SEMICS microtest phase cannot pump
        /// blind: RunFor(3000) gave no progress and no early exit, so a test that finished early still
        /// burned the whole budget and a slow one died invisibly at the hang timeout. Returns the pump
        /// count when a marker was seen, or -1 on cap. [#56 2026-08-23]</summary>
        private int PumpUntilMarkerLogging(string phase, int cap, params string[] markers)
        {
            int at = ConsoleLength();
            for (int i = 0; i < cap; i++)
            {
                Pump();
                string t = ConsoleText();
                if (i % 25 == 0)
                {
                    // Log the CONSOLE TAIL as well as the microword state. Without it a stall shows only
                    // frozen counters and you cannot see WHAT the guest is waiting for - which is exactly
                    // how the "Test system:" sub-prompt went unnoticed. The tail is the guest's own words.
                    string newTxt = t.Length > at ? t.Substring(at) : "";
                    string shown = newTxt.Length <= 220 ? newTxt : newTxt.Substring(newTxt.Length - 220);
                    LiveLog($"[{phase} pump {i}/{cap}] " + MicroStateLine(phase)
                        + " | console+: " + shown.Replace("\r", "\\r").Replace("\n", "\\n"));
                }
                if (t.Length > at)
                {
                    for (int m = 0; m < markers.Length; m++)
                    {
                        if (t.IndexOf(markers[m], at, System.StringComparison.Ordinal) >= 0)
                        {
                            LiveLog($"[{phase}] marker '{markers[m]}' after {i + 1} pumps");
                            return i + 1;
                        }
                    }
                }
            }
            LiveLog($"[{phase}] CAP {cap} pumps with no marker - " + MicroStateLine(phase));
            return -1;
        }

        /// <summary>Drive TPE's RUN dialogue to completion, answering whatever it asks until the "TPE&gt;"
        /// prompt returns (test finished) or a hard cap.
        ///
        /// WHY GENERIC: TPE's RUN is a CHAIN of prompts, and each answer reveals the next one. Chasing
        /// them one at a time cost a full ~20-minute run per discovered prompt ("Test system:", then
        /// "Test no. (1 to N dec):", then "User-interupt error (Yes or No):"...). Every miss looked
        /// identical - a silent console and a frozen uTicks - because the 5000 is simply never started
        /// until the dialogue completes. So answer by PATTERN and keep going.
        ///
        /// Re-answering is prevented by advancing <c>at</c> past everything already consumed after each
        /// reply, so each prompt instance is answered exactly once. Unknown prompts are logged verbatim
        /// (and end the loop at the cap) rather than silently ignored - a new prompt must be VISIBLE,
        /// not look like a hang. [#56 2026-08-23]</summary>
        private int DriveTpeDialogue(string phase, string tname, int testNo, int cap)
        {
            // BUG FIXED 2026-08-23: this used to start with `at = ConsoleLength()` and then only ever look
            // at text printed AFTER that point. But when we are called, TPE has ALREADY printed the prompt
            // it is waiting on (e.g. "User-interupt error  (Yes or No): ") - that text is behind `at`, so
            // it was invisible. TPE waited for our input while we waited for output it had already sent:
            // a deadlock that logged an EMPTY "console+:" and a frozen uTicks, looking exactly like the
            // machine being stuck. So FIRST answer whatever is already pending on the last (unterminated)
            // console line, then fall through to the new-text loop.
            // MODEL: a terminal is only ever waiting at the LAST, UNTERMINATED console line. Matching
            // anywhere in the new text was wrong and actively harmful: TPE's test HEADER contains the
            // words "Test system:   ALU-VERIFY-B00" as a REPORT, so the old code matched it, typed the
            // system name again, and injected a stray keystroke into a test that had already started
            // (it got eaten by the "Input type :" prompt, after which everything went silent). Look at
            // the tail line only, and never answer the same tail twice. [#56 2026-08-23]
            // STABILITY GATE - the piece the "last unterminated line" rule alone was missing. A line that
            // is still BEING PRINTED also has no terminator, so it transiently looks like a prompt: the
            // matcher caught SEMICS's report header half-emitted as "Test system:   ALU-VERIFY-B0" and
            // typed the system name into an already-running test, which parked the CPU at NOTHING. The
            // real discriminator is TIME: a prompt the guest is waiting on stays byte-identical pump
            // after pump, while a mid-emission line changes on the very next pump. So only answer a tail
            // that has been unchanged for StablePumps consecutive pumps. [#56 2026-08-23]
            const int StablePumps = 3;
            string lastAnswered = null;
            string prevTail = null;
            int stable = 0;
            int at = ConsoleLength();
            for (int i = 0; i < cap; i++)
            {
                string t = ConsoleText();
                string tail = LastConsoleLine(t);
                if (string.Equals(tail, prevTail, System.StringComparison.Ordinal)) stable++;
                else { prevTail = tail; stable = 0; }
                if (i % 25 == 0)
                {
                    string nt = t.Length > at ? t.Substring(at) : "";
                    string shown = nt.Length <= 200 ? nt : nt.Substring(nt.Length - 200);
                    LiveLog($"[{phase} pump {i}/{cap}] " + MicroStateLine(phase)
                        + $" | stable={stable} | tail: " + tail.Replace("\r", "\\r").Replace("\n", "\\n")
                        + " | console+: " + shown.Replace("\r", "\\r").Replace("\n", "\\n"));
                }
                if (tail.IndexOf("TPE>", System.StringComparison.Ordinal) >= 0)
                {
                    LiveLog($"[{phase}] TPE> returned after {i} pumps - dialogue complete");
                    return i;
                }
                string ans = MatchTpePrompt(tail, tname, testNo);
                if (ans != null && stable >= StablePumps
                    && !string.Equals(tail, lastAnswered, System.StringComparison.Ordinal))
                {
                    LiveLog($"[{phase}] prompt -> answering '{ans}' (stable {stable}) | tail: "
                        + tail.Replace("\r", "\\r").Replace("\n", "\\n"));
                    Type(ans);
                    lastAnswered = tail;
                    prevTail = null;
                    stable = 0;
                    at = ConsoleLength();
                }
                Pump();
            }
            LiveLog($"[{phase}] CAP {cap} pumps, no TPE> - last console: "
                + Tail(400).Replace("\r", "\\r").Replace("\n", "\\n"));
            return -1;
        }

        /// <summary>The last, unterminated console line - i.e. the prompt the guest is actually sitting on.
        /// Trailing CR/LF are stripped first so a finished line never masquerades as a pending prompt.
        /// [#56 2026-08-23]</summary>
        private static string LastConsoleLine(string console)
        {
            if (string.IsNullOrEmpty(console)) return "";
            int end = console.Length;
            // A real prompt leaves the cursor MID-LINE. If the buffer ends with CR/LF the guest has
            // finished that line and is not sitting on it, so report "nothing pending". Stripping the
            // newlines instead would let a COMPLETED line (e.g. the header "Test system:   ALU-VERIFY-B00")
            // pose as a prompt - which is precisely the stray-keystroke bug this rewrite removes.
            char last = console[end - 1];
            if (last == '\r' || last == '\n') return "";
            int start = end - 1;
            while (start > 0 && console[start - 1] != '\r' && console[start - 1] != '\n') start--;
            return console.Substring(start, end - start);
        }

        /// <summary>Map a chunk of TPE console text to the answer it is asking for, or null if it holds no
        /// prompt we know. Kept as ONE table so the pending-prompt path and the new-text path in
        /// DriveTpeDialogue cannot drift apart. [#56 2026-08-23]</summary>
        private static string MatchTpePrompt(string seg, string tname, int testNo)
        {
            if (string.IsNullOrEmpty(seg)) return null;
            // "Test system:" appears TWICE with different meanings: as the PROMPT (nothing after the
            // colon - the cursor waits there) and inside SEMICS's report HEADER ("Test system:
            // ALU-VERIFY-B00"), which must never be answered. Only treat it as a prompt when the text
            // after the colon is blank. [#56 - this line caused two stray-keystroke regressions]
            int ts = seg.IndexOf("Test system:", System.StringComparison.Ordinal);
            if (ts >= 0)
                return seg.Substring(ts + "Test system:".Length).Trim().Length == 0 ? tname : null;
            if (seg.IndexOf("Test no.", System.StringComparison.Ordinal) >= 0)
                return testNo.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // "User-interupt error  (Yes or No):" (TPE's own spelling) and friends: decline, so the test
            // runs straight through unattended instead of stopping to wait on an operator.
            if (seg.IndexOf("(Yes or No)", System.StringComparison.Ordinal) >= 0) return "No";
            if (seg.IndexOf("(All/Parts/No)", System.StringComparison.Ordinal) >= 0) return "ALL";
            // DO NOT add a pattern for " Input type :  1   Repetition :      1".
            // MEASURED 2026-08-23: it is a STATUS DISPLAY, not a prompt. Proof: (a) it already CONTAINS
            // its values; (b) our keystrokes there NEVER ECHO, while input at the real prompts
            // ("Test no.", "User-interupt error") echoes immediately; (c) neither a bare CR nor "1"
            // advanced it - 600 pumps of silence each. Answering it just injects a stray keystroke, the
            // same class of bug as the "Test system:" header match. SEMICS is not waiting for the
            // terminal here - it has already told the ND-5000 to start ("Start address: 100B") and is
            // waiting for the CPU, which halts at NOTHING instead of running the loaded test.
            return null;
        }

        /// <summary>Parse N out of TPE's "Test no. (1 to N dec): " prompt, searching only console text
        /// added after <paramref name="from"/>. N is read by TPE out of the LOADED test system, so it
        /// differs per system (ALU-VERIFY-B00 = 2) - never hardcode it. Returns 1 if the range cannot be
        /// found, so a parse miss runs one test rather than none. [#56 2026-08-23]</summary>
        private static int ParseTestNoMax(string console, int from)
        {
            if (string.IsNullOrEmpty(console) || from < 0 || from >= console.Length) return 1;
            int p = console.IndexOf("Test no.", from, System.StringComparison.Ordinal);
            if (p < 0) return 1;
            int to = console.IndexOf(" to ", p, System.StringComparison.Ordinal);
            if (to < 0) return 1;
            to += 4;
            int e = to;
            while (e < console.Length && console[e] >= '0' && console[e] <= '9') e++;
            if (e == to) return 1;
            return int.TryParse(console.Substring(to, e - to), out int n) && n >= 1 ? n : 1;
        }

        private int TypeThenExpect(string text, int maxPumps, params string[] markers)
        {
            int at = ConsoleLength();
            Type(text);
            return RunUntilAny(at, maxPumps, markers);
        }

        // PER-PHASE WALL-CLOCK (task #55, 2026-08-21): measure where each console command's time
        // actually goes instead of guessing "~30s per ACCP command". Set at "at RUNNING"; every
        // MicroStateLine call appends dt/pumps since the PREVIOUS milestone and resets, so each
        // "after <command>" line carries the cost of exactly that command.
        private System.Diagnostics.Stopwatch _phaseSw;
        private long _phasePumps;

        /// <summary>One-line snapshot of the microword CPU's own registers. The decisive field is
        /// <c>P</c>: if it ADVANCES across @nd-500 / start-swapper the microword CPU is executing
        /// ND-500 code forward - unlike the functional CpuND500, which froze at 0x08008255.</summary>
        private string MicroStateLine(string label)
        {
            // Per-phase timing delta since the previous milestone (task #55). Measurement only.
            string timing = "";
            if (_phaseSw != null)
            {
                long dp = _totalPumps - _phasePumps;
                timing = $" | dt={_phaseSw.Elapsed.TotalSeconds:F1}s pumps={dp} "
                       + $"({dp * (long)BatchCycles / 1_000_000}M instr)";
                _phaseSw.Restart();
                _phasePumps = _totalPumps;
            }
            // GIVEINT forward-vs-command probe (task #55, 2026-08-21): fwd = microcode AIB frames that
            // reached the ND-100 over the octobus (the answer-completion interrupt SINTRAN waits for);
            // cmd = AIB writes swallowed as ACCP commands (never reach the ND-100). If cmd climbs while
            // fwd stays 0, the microcode's GIVEINT completion never reaches SINTRAN -> SINTRAN spins its
            // poll timeout = the ~600M-instr-per-command slowness. kicks = _kicksEnabled gate state.
            var stn = _att?.Station;
            // Microword tick + idle-tick counts (task #55, 2026-08-22): a running total; read the DELTA
            // between two "after <command>" lines to see how many microword ticks a console command cost
            // and how many of those were pure IDLE-poll spin. If idle ~= total, a microword idle-skip
            // (analog of the ND-100 level-0 idle-skip) recovers that wall-clock.
            string aib = stn != null
                ? $" AIBfwd={stn.MicroAibForwardCount} AIBcmd={stn.MicroAibCommandCount} kicks={stn.KicksEnabled}"
                  + $" uTicks={stn.MicrowordTickCount} uIdle={stn.MicrowordIdleTickCount} uSkip={stn.MicrowordIdleSkipClocks}"
                  + $" [anchor={stn.MicrowordAnchorHits} noAflag={stn.MicrowordNoSkipAflag} noX5act={stn.MicrowordNoSkipX5act}]"
                : "";
            return $"[{label}] micro Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)} P=0x{_cpu.Regs.P:X8} "
                 + $"L=0x{_cpu.Regs.L:X8} X1=0x{_cpu.Regs.Wrf[0]:X8} stopped={_cpu.State.Stopped} "
                 + $"station={_att.StationNumber}{aib}{timing}";
        }

        /// <summary>
        /// Bounds-safe peek into the microword CPU's memory, for DIAGNOSTIC dumps only.
        ///
        /// WHY THIS EXISTS (2026-08-24): a successful <c>TryTranslateProcessData</c> does NOT
        /// guarantee the physical address it hands back is backed by anything. The microword CPU's
        /// memory is an <c>MpmBackedMicroMemory</c>: addresses inside the 5MPM window go to the
        /// shared RAM, and EVERYTHING ELSE falls through to a plain <c>ArrayMicroMemory</c> whose
        /// <c>Bytes</c> array is finite and indexed with no check at all
        /// (<c>IMicroMemory.cs:82</c>). So a translation that resolves to a physical page above that
        /// array - exactly what a half-seeded page table produces - throws
        /// <c>IndexOutOfRangeException</c> from inside the dump.
        ///
        /// MEASURED: the CODE-13 descriptor scan below walks 0x80 descriptors at seg-1
        /// 0x08038000; the run on 2026-08-24 translated one of them to a physical address outside
        /// the local array and the exception killed the whole capture at the 10m19s mark, AFTER a
        /// clean boot and a full drive. The machine was fine - the PROBE crashed, and destroyed the
        /// very evidence it had just spent ten minutes collecting.
        ///
        /// A diagnostic must never be able to fail the run it is diagnosing. Note the failure is
        /// reported, not swallowed: an out-of-bounds translate is itself a finding (it means the
        /// page tables resolved to a page that does not exist), so callers count and print it
        /// SEPARATELY from a translate failure - the two mean different things.
        /// </summary>
        /// <param name="phys">Physical byte address, as returned by a translate call.</param>
        /// <param name="width">Access width in bytes (1/2/4).</param>
        /// <param name="value">The value read, or 0 when the read was out of bounds.</param>
        /// <returns>True when the read landed inside backing memory.</returns>
        private bool TryMicroRead(uint phys, int width, out uint value)
        {
            try
            {
                value = _cpu.Memory.Read(phys, width);
                return true;
            }
            catch (IndexOutOfRangeException)
            {
                // Translated to a page with no backing store - see the summary above.
                value = 0;
                return false;
            }
            catch (ArgumentOutOfRangeException)
            {
                // Same class of failure from a backing store that range-checks instead of indexing.
                value = 0;
                return false;
            }
        }

        /// <summary>Shared login + @nd-500 + status + start-swapper drive, capturing the microword
        /// CPU register progression at each step. Used by the parked (milestone 2) and run-thread
        /// (milestone 3) probes so the ONLY difference between them is the run-thread mode.</summary>
        private void DriveNd500AndCapture()
        {
            // PHASE TIMING (2026-08-18): measure where the wall-clock actually goes - cold boot vs the
            // swapper observe phase - instead of guessing. Stopwatch is measurement only; it does NOT
            // affect the deterministic count-based driving.
            // Fresh live log for the WHOLE run (2026-08-21): setup + observe both stream here so an
            // external tail sees which console command is slow/stuck, not just the observe phase.
            try { if (File.Exists(LiveLogPath)) File.Delete(LiveLogPath); } catch { }
            LiveLog("===== BOOT+SETUP PHASE start (streaming setup milestones live) =====");
            var swBoot = System.Diagnostics.Stopwatch.StartNew();
            long pumpsBefore = _totalPumps;
            Assert.That(RunUntil("SINTRAN III RUNNING", 20_000), Is.True,
                "boot reached 'SINTRAN III RUNNING' with the microword CPU attached");
            swBoot.Stop();
            LiveLog($"----- PHASE TIMING: boot-to-RUNNING = {swBoot.Elapsed.TotalSeconds:F1}s "
                + $"in {_totalPumps - pumpsBefore} pumps ({(_totalPumps - pumpsBefore) * (long)BatchCycles / 1_000_000}M ND-100 instr) -----");
            LiveLog(MicroStateLine("at RUNNING"));
            // Arm the per-phase clock now: every subsequent "after <command>" milestone reports the
            // wall-clock + pump cost of exactly that command (task #55 measurement).
            _phaseSw = System.Diagnostics.Stopwatch.StartNew();
            _phasePumps = _totalPumps;
            // Task #55 diag: set idle-skip on the GUARANTEED-LIVE running CPU (the Setup-time set may
            // have hit a stale instance) AND decode the ENT0 idle loop so we can see whether WAIT
            // (octal 151000-151377) is actually in it - if not, the WAIT-hook can never fire.
            bool idleSkip = _machine.TryEnableDeterministicIdleSkip();
            // Decode the ENT0 idle loop (011302-011306) so we KNOW its wake mechanism (RULE #0b):
            // register countdown? memory-flag poll? - the raw words showed no WAIT and no IOX.
            var sbDis = new System.Text.StringBuilder($"[idle-skip] enabled={idleSkip} | ENT0 disasm:");
            if (_machine.Dbg_Cpu != null)
                for (uint a = 0x12C2; a <= 0x12C6; a++)
                {
                    ushort op = (ushort)(_machine.Dbg_Cpu.ReadPhysicalMemory(a, true) & 0xFFFF);
                    sbDis.Append($" [{Convert.ToString((int)a, 8)}o]{_machine.Dbg_Cpu.DisassembleWord(a, op)}");
                }
            LiveLog(sbDis.ToString());
            // NOTE (task #55, 2026-08-21): forcing _att.Station.EnableKicks() here did NOT speed up the
            // status command (still ~18min) and AIBfwd/AIBcmd stayed 0 during status - so the status spin
            // is NOT the microcode GIVEINT/kicks path (that gate is separately proven correct by
            // OctobusND5000Tests 43/43). The ~600M-instr status spin is SINTRAN-side ND-100 code; needs an
            // ND-100 PC trace of the nd-500-mon status handler to locate. Experiment reverted.

            // Reset the (capped) X5ACT-candidate capture so the ND-500-command-phase zero-writes -
            // the real post-STARTMIC activation we care about - are captured fresh, not crowded out
            // by the thousands of zero-writes the boot itself made.
            _att.Station.ClearActivationCandidates();

            // Watch the CPU's own MPM writes during the drive: is the started microcode now attempting
            // mailbox answers (writing N5STA/ring), and where? (view = 0-based Port-B address.)
            var mmem = (RetroCore.Buses.NDBus.MpmBackedMicroMemory)_cpu.Memory;
            long mpmWrites = 0;
            var firstWrites = new System.Collections.Generic.List<string>();
            object wgate = new object();
            // READ trace of the mailbox region (view 0x8800-0x8940 = header + ext block): the microcode
            // spins in LOCK_QUE reading the queue semaphore; this shows WHICH cell it reads and the value
            // it treats as "occupied". Self-nulls after 50 captures (reads are hot).
            var firstReads = new System.Collections.Generic.List<string>();
            // Capture MICFU/N5STA of messages the microcode processes: the write trace showed messages
            // at 0x8E30 / 0xC130 (msg base). MICFU = msg+6 (word3, byte 0xC). Filter to the message +
            // ring region and record ONLY MICFU-looking reads (a small word 1..0o50 at a *C offset), so
            // we can see whether SINTRAN ever sends a swapper 3START (MICFU=0o23=0x13) vs only 3RMICV(1).
            mmem.ReadObserver = (view, ram, width, val) =>
            {
                bool msgRegion = (view >= 0x8E00 && view < 0x8F80) || (view >= 0xC100 && view < 0xC300);
                bool looksMicfu = (view & 0xF) == 0xC && val != 0 && val <= 0x50;
                if (msgRegion && looksMicfu)
                {
                    lock (wgate)
                    {
                        if (firstReads.Count < 50)
                            firstReads.Add($"MICFU? view=0x{view:X6} ram=0x{ram:X8} => 0x{val:X4} (Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)})");
                        else
                            mmem.ReadObserver = null;
                    }
                }
            };

            // WHERE-DO-PAGES-LAND histogram (2026-08-11 swapper cold-start): the microcode services
            // MSG_PHYSWR (swapper-page loads); this 0x10000-granular histogram of CPU write addresses
            // shows the full distribution - the mailbox region (~0x8000) vs the swapper page region -
            // so we can see where the swapper lands under Port-B and whether it is a sane physical map.
            var writePages = new System.Collections.Generic.SortedDictionary<uint, long>();
            // 2KB-granular histogram + exact writes for the CODE-PAGE bucket (view 0x20000-0x2FFFF): the
            // swapper's segment-1 fetch resolves (MMS walk) to phys page 0x53 = view 0x29800 in THIS bucket,
            // but that page reads zero. This tells us where SINTRAN's 23 writes in this 64KB block actually
            // landed - i.e. whether the swapper CODE was copied here at all, and to which 2KB page/offset.
            // [swapper code-load hunt 2026-08-17]
            var codeBucket2k = new System.Collections.Generic.SortedDictionary<uint, long>();
            var codeBucketWrites = new System.Collections.Generic.List<string>();
            mmem.WriteObserver = (view, ram, width, val) =>
            {
                lock (wgate)
                {
                    mpmWrites++;
                    uint page = view & 0xFFFF0000u;
                    writePages[page] = (writePages.TryGetValue(page, out long c) ? c : 0) + 1;
                    if (view >= 0x20000u && view < 0x30000u)
                    {
                        uint p2k = view & 0xFFFFF800u;
                        codeBucket2k[p2k] = (codeBucket2k.TryGetValue(p2k, out long c2) ? c2 : 0) + 1;
                        if (codeBucketWrites.Count < 60)
                            codeBucketWrites.Add($"view=0x{view:X6} w{width} := 0x{val:X8} (Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)})");
                    }
                    // Skip the FILL_CC cache-fill noise (view=0 region) and capture only MAILBOX-region
                    // writes (view >= 0x8000, i.e. the 0x8800 header / 0x8900 ext block / 0xBE30 message /
                    // 0xC600 ring) - those ARE the 3RMICV/answer protocol we care about.
                    if (view >= 0x8000 && firstWrites.Count < 80)
                        firstWrites.Add($"view=0x{view:X6} ram=0x{ram:X8} w{width} := 0x{val:X8} (Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)})");
                }
            };

            try
            {
                RunFor(200);
                _machine.SerialDataOutput(ESC);
                int enterAt = RunUntilAny(ConsoleLength(), 3_000, "ENTER");
                TestContext.Out.WriteLine($"----- ESC -> ENTER: {(enterAt >= 0 ? "OK" : "STALL")} -----");

                if (enterAt >= 0)
                {
                    int a = ConsoleLength();
                    Type("system");
                    RunUntilAny(a, 3_000, "PASSWORD");
                    int b = ConsoleLength();
                    Type(""); // CR only, no password on this image
                    RunUntilAny(b, 3_000, "@");
                }

                // RULE #0b PC histogram + LOOP DECODE: @nd-500 burns ~48M ND-100 instrs with the
                // microword CPU IDLE (uTicks=0 - measured 2026-08-22), so the whole cost is ND-100-side.
                // The batch-end histogram only SAMPLES; to NAME the loop we also decode it - type the
                // command, pump a few times to reach the STEADY-STATE spin, then arm the bounded full
                // trace and capture ONE window from inside the spin (DumpInstrLoop collapses it to the
                // loop body + the cell it polls, greppable against the carved .asm).
                _pcHist = new System.Collections.Generic.Dictionary<uint, int>(256);
                int nd500at = ConsoleLength();
                Type("nd-500");
                int nd500 = -1;
                for (int p = 0; p < 3_000; p++)
                {
                    Pump();
                    string w = ConsoleText();
                    if (w.Length > nd500at)
                    {
                        string win = w.Substring(nd500at);
                        if (win.Contains("N500:") || win.Contains("ND-5000:")) { nd500 = 0; break; }
                    }
                    if (p >= 6)
                    {
                        // Mid-spin: capture the loop ONCE, then let the loop below finish the command.
                        RetroCore.CPU.ND100.CpuND100.DiagInstrLog.Clear();
                        RetroCore.CPU.ND100.CpuND100.DiagInstrTraceMax = 20000;
                        RetroCore.CPU.ND100.CpuND100.DiagInstrTrace = true;
                        Pump(); // fills 20000 entries from inside the steady-state spin
                        RetroCore.CPU.ND100.CpuND100.DiagInstrTrace = false;
                        DumpInstrLoop("@nd-500 spin");
                        nd500 = RunUntilAny(nd500at, 3_000, "N500:", "ND-5000:");
                        break;
                    }
                }
                LiveLog(MicroStateLine($"after @nd-500 ({(nd500 >= 0 ? "entered" : "STALL")})"));
                if (_machine.Dbg_Cpu != null)
                    LiveLog($"[idle-skip counters] entries={_machine.Dbg_Cpu.IdleSkipEntries} "
                        + $"pulses={_machine.Dbg_Cpu.IdleSkipPulses}");
                DumpPcHistogram("@nd-500", 25);

                // FAST DIAGNOSTIC EXIT (task #55): when ND5000_TRACE_ND500_ONLY is set, stop right after
                // the @nd-500 loop decode - skip the slow status/give-pages phases so a loop-hunt rerun
                // is ~2.5min (boot + @nd-500), not the full ~10min drive. Unset in a normal run.
                if (System.Environment.GetEnvironmentVariable("ND5000_TRACE_ND500_ONLY") == "1")
                {
                    LiveLog("----- ND5000_TRACE_ND500_ONLY set: stopping after @nd-500 loop decode -----");
                    return;
                }

                // STATUS: measured at 694M MICROWORD ticks with uIdle(0x29B8)=54 (2026-08-22), so the spin
                // is a microcode loop that is NOT the 0x29B8 IDLE entry (after-status Mpc was 0o16564, the
                // SCAN_ACCP poll region 0o16554). Arm the microword Mpc histogram AND the ND-100 PC
                // histogram across status so we can name BOTH the microcode spin addresses and any ND-100
                // spin. The microword histogram is the decisive one - it points at the exact microwords a
                // microword idle-skip must recognise.
                _pcHist = new System.Collections.Generic.Dictionary<uint, int>(256);
                if (_att?.Station != null) _att.Station.MicrowordMpcHist = new long[16384];
                int st = TypeThenExpect("status", 3_000, "N500:", "ND-5000:");
                LiveLog(MicroStateLine($"after status ({(st >= 0 ? "ok" : "STALL")})"));
                DumpPcHistogram("status", 25);
                DumpMicrowordMpcHistogram("status", 30);

                // MEMORY-CONFIGURATION (LIMEM, MON60 060B): prints this image's ND-500 memory map -
                // crucially the ND-100 page that maps to ND-500 physical address 0 (= ADRZERO, N500DF+60B,
                // set by DEFINE-MEMORY-CONFIGURATION). Our emulator HARDCODES ND-500 page 0 = ND-100 byte
                // 0x420000 (page 004100B); if this image's ADRZERO differs, the ND-100-written swapper code
                // lands skewed vs where the ND-500 MMS reads it (measured: code at phys page 0xE9, page
                // table target 0x53 = 0x96-page skew). Capture the console output to read the real value.
                // [swapper code-load base 2026-08-17]
                int mcAt = ConsoleLength();
                int mc = TypeThenExpect("memory-configuration", 5_000, "N500:", "ND-5000:");
                LiveLog(MicroStateLine($"after memory-configuration ({(mc >= 0 ? "ok" : "STALL")})"));
                {
                    string mcTxt = ConsoleText();
                    string tail = mcAt < mcTxt.Length ? mcTxt.Substring(mcAt) : "(no console delta)";
                    TestContext.Out.WriteLine("----- MEMORY-CONFIGURATION (LIMEM) OUTPUT: ND-100 page for ND-500 addr 0 = ADRZERO -----");
                    foreach (var line in tail.Split('\n')) TestContext.Out.WriteLine("  MC| " + line.TrimEnd('\r'));
                }

                // ---- DOMAIN-0 DIT OBSERVATION (2026-08-19, Ronny: "dump shared memory in the boot") ----
                // The swapper hangs because pcb_pia (ND-500 phys 0xC8 = DeviceRAM 0x4200C8) reads 0. The
                // microcode reads it from the domain-0 DIT at ND-500 phys 0x80 = DeviceRAM 0x420080 (Port-B).
                // Ronny's documented ND-500 bring-up is:
                //     MASTER-CLEAR / LOAD-CONTROL-STORE (SYSTEM)CONT-STORE-DATA / MICRO-START 0 /
                //     LOAD-SWAPPER (SYSTEM)SWAP / START-SWAPPER / GIVE-N500-PAGES 1000B
                // Our boot has been running ONLY start-swapper (relying on the disk's warm-start state) and
                // SKIPPING load-swapper. If LOAD-SWAPPER (SYSTEM)SWAP is what places the swapper's domain
                // table (with pcb_pia=1), we never did it. Dump the DIT BEFORE, drive load-swapper, dump AFTER.
                DumpMpm(0x420080, 0x40, "domain-0 DIT (phys 0x80) BEFORE load-swapper");
                int lsw = TypeThenExpect("load-swapper (SYSTEM)SWAP", 3_000, "N500:", "ND-5000:");
                LiveLog(MicroStateLine($"after load-swapper ({(lsw >= 0 ? "prompt back" : "STALL/no prompt")})"));
                {
                    // Capture whatever the console printed (e.g. an error like NO SUCH FILE, or silence on OK).
                    string lswTxt = ConsoleText();
                    int tailStart = System.Math.Max(0, lswTxt.Length - 240);
                    TestContext.Out.WriteLine("----- LOAD-SWAPPER console tail: " + lswTxt.Substring(tailStart).Replace("\r", "").Replace("\n", " | "));
                }
                DumpMpm(0x420080, 0x40, "domain-0 DIT (phys 0x80) AFTER load-swapper");

                // ★ CONTEXT-BLOCK +0x08 (B / initial stack base) CHECK [2026-08-20]. ROOT CAUSE: the swapper's
                // frame base B loads as 0 (→ stack builds at phys ~0xC8 in the mailbox page → frame locals read
                // 0 → code 13). CNTXTLOAD loads B from context-block +0x08 (MICRO-5800-B30.md µ014755, dest
                // 228→Regs.B; wiring OK, agent a1ade). So B=0 means +0x08 READS 0 - a cold swapper never
                // CNTXTSAVEd, so its saved-B slot is unseeded. Dump the register/context block CNTXTLOAD reads
                // (ND-500 phys 0x2A000 → ram 0x44A000, per memory-configuration "register block ... 00000520000"):
                // +0x00 should be the entry P (0x08000004), +0x08 is the saved B / initial stack base. +0x08==0
                // CONFIRMS the fix locus = seed the swapper's initial B/stack base. Also dump the SRF17-derived
                // PCB context block (base = SRF17*256 + 0x800) in case CNTXTLOAD reads THAT instead.
                DumpMpm(0x44A000u, 0x40, "swapper CTX/REGISTER block @phys0x2A000: +0x00=P +0x04=L +0x08=B +0x0C=R +0x10=X1..");
                {
                    uint x5cpu = _cpu.Regs.Srf[0x404]; // best-effort X5CPU; the 0x2A000 dump above is the decisive one
                    uint pcbBase = (x5cpu + 1) * 256u + 0x800u;
                    TestContext.Out.WriteLine($"  X5CPU(srf 0o2004)=0x{x5cpu:X8} => PCB ctx base (SRF17*256+0x800)=0x{pcbBase:X8} (view) => ram 0x{0x420000u + pcbBase:X8}");
                    if (0x420000u + pcbBase + 0x40u < 0xC20000u)
                        DumpMpm(0x420000u + pcbBase, 0x40, $"swapper PCB ctx @SRF17*256+0x800 (view 0x{pcbBase:X}): +0x00=P +0x08=B");
                }

                // ---- GIVE-N500-PAGES (2026-08-20 code-13 fix experiment) ----
                // MEASURED root cause of "Fatal error from Swapper" reason 13: the swapper's page-frame
                // RESOLVE worker 0o32100 reads the seg-1 "Table A" physical-segment descriptor at
                // 0x08038000+b.24*0o144 and finds NO valid slot (link=0 / validity bits clear) - because
                // the physical-page POOL it allocates frames from is EMPTY. Table A is filled ON DEMAND
                // from that pool; the pool is fed ONLY by SINTRAN's GIVE-N500-PAGES (MON 60 052B G5PAG) -
                // the swapper has no self-seed path (swapper-k01-pseg.asm:4073-4078; carve agent 2026-08-20).
                // Our drive ran STATUS/MEMORY-CONFIGURATION/LOAD-SWAPPER/START-SWAPPER but NEVER gave pages,
                // so the pool is empty and the swapper's first frame allocation dies with code 13 as its
                // first MON. Manual (SINTRAN-Commands.md:8049 GIVE-N500-PAGES <no. of pages>, SYSTEM-only):
                // "every page in shared memory belongs to ND-100 until GIVE-N500-PAGES releases them to the
                // ND-500". Issue it BEFORE start-swapper (the swapper needs frames DURING its own init).
                // 1000B (octal) = 512 pages = Ronny's documented bring-up count. This is a LIVE-SINTRAN
                // command (real nd-500-mon handles G5PAG), so success = SINTRAN populates the pool the
                // microword swapper then reads. Watch the descriptor-table probe below for a NON-empty scan.
                //
                // ==== CORRECTED BRING-UP ORDER (2026-08-20, Ronny: "swapper needs to be started" FIRST).
                // Carve (ND-30.003.007): LOAD-SWAPPER -> START-SWAPPER -> GIVE-N500-PAGES -> SET-ND-500-AVAILABLE.
                // The swapper must reach its idle work loop (announce, savedP 0x08008255) BEFORE the give, so
                // it can process the page-give as an fn-3 (MSWMI) SWMSG and seed Table A. Our earlier runs did
                // give-BEFORE-start; now we START first, let the swapper reach idle, THEN give.
                // GROUND-TRUTH macro-instruction P-trace [2026-08-20, Ronny: find OUR bug, don't assume].
                // Capture the swapper's EXACT cold-start control-flow path so we can see how it reaches its
                // page-frame allocator (0x08003440) and the code-13 fatal (0x08000687) - and find the wrong
                // branch/value OUR CpuND5000UC computed to send it there, by comparing the path to swapper-k01.asm.
                _cpu.DebugPTraceEnabled = true;
                _cpu.DebugPTraceCount = 0;
                // Capture the resident-PTE read at routine 1000001165 (0x08000275): dmof @0x080002BF reads
                // the PTE for the swapper's resident page; branch `if != 0 skip-alloc` @0x080002CF; if the
                // PTE is ZERO it falls to the allocate-from-pool call @0x080002D6 -> code 13. So the PTE
                // VALUE the read returns (and the address b.44 it reads) IS the leaf root cause: non-zero
                // (real machine) = skip alloc; zero (our bug) = alloc against empty pool = fatal.
                // (carve: swapper-k01-pseg.asm:198-231, agent 2026-08-20.)
                // Target the REAL alloc-decision region from the ND-5000 macro-P path (K01 addresses did not
                // map): 0x08002Cxx (decide) -> allocator 0x08003440 -> resolver 0x0800309A. Capture BOTH the
                // raw reads (ram/view/value) AND the memOp+resolved-phys (DataResolveLog) so we see which read
                // resolves FLAT (ram=view+0x420000, value 0) where it should be process-seg-relative.
                const uint DecLo = 0x08002C00u, DecHi = 0x080034A0u;
                _cpu.DataResolveLo = DecLo; _cpu.DataResolveHi = DecHi; _cpu.DataResolveLog.Clear();
                var coldMem = (RetroCore.Buses.NDBus.MpmBackedMicroMemory)_cpu.Memory;
                var coldSavedRO = coldMem.ReadObserver;
                var pteReads = new System.Collections.Generic.List<string>();
                // CNTXTLOAD register-load reads: the register block @0x2A000 is all-zero yet the swapper runs
                // (P loaded), so CNTXTLOAD reads the context from ELSEWHERE. Capture the reads at the register-
                // load microwords (µ014750..014770 = Mpc 0x1A28..0x1A38: +0x00→P µ014751, +0x08→B µ014753/755)
                // to see the REAL context-block address and the B value it loads (expected 0 = the bug).
                var cntxtReads = new System.Collections.Generic.List<string>();
                object coldGate = new object();
                coldMem.ReadObserver = (view, ram, width, val) =>
                {
                    uint p = _cpu.Regs.P;
                    ushort mpc = _cpu.State.Mpc;
                    // Register-load (P@µ014751=0x19E9, B@µ014753/755=0x19EB/0x19ED) through PIA-derive (0x1A3E).
                    if (mpc >= 0x19E0 && mpc < 0x1A40)
                        lock (coldGate) { if (cntxtReads.Count < 120) cntxtReads.Add($"Mpc=0o{Convert.ToString(mpc, 8)}(0x{mpc:X4}) view=0x{view:X8} ram=0x{ram:X8} w{width} => 0x{val:X8}"); }
                    if (p >= DecLo && p < DecHi)
                        lock (coldGate) { if (pteReads.Count < 120) pteReads.Add($"P=0x{p:X8} rd ram=0x{ram:X8} view=0x{view:X8} w{width} => 0x{val:X8}"); }
                };
                int ssPre = TypeThenExpect("start-swapper", 150, "N500:", "ND-5000:");
                LiveLog(MicroStateLine($"after START-SWAPPER (pre-give) ({(ssPre >= 0 ? "prompt back" : "no prompt")})"));
                {
                    // Let the swapper run: does it reach idle (announce, no stop) or fault at cold-start? Break
                    // early on a stop (fault) so we do not burn pumps on a dead swapper. bridge.Calls==1 with a
                    // NON-fatal savedP (0x08008255) = it announced/reached idle = ready to receive the give.
                    var preAtt = _att as Nd5000MicrocodeCpuAttachment;
                    var preBr = preAtt?.Bridge;
                    int preStopAt = -1;
                    for (int p = 0; p < 120; p++) { Pump(); if (_cpu.State.Stopped != 0) { preStopAt = p; break; } }
                    TestContext.Out.WriteLine($"  START-SWAPPER run: P=0x{_cpu.Regs.P:X8} Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)} "
                        + $"stopped={_cpu.State.Stopped} stopAtPump={preStopAt} bridge.Calls={preBr?.Calls} "
                        + $"(fatal if P=0x08000687; announced/idle if reached ~0x08008255 without stop)");

                    // Dump the macro-P path (unique-consecutive, to compress tight loops) leading to the fatal.
                    _cpu.DebugPTraceEnabled = false;
                    long total = _cpu.DebugPTraceCount;
                    int window = (int)System.Math.Min(total, 8192);
                    TestContext.Out.WriteLine($"----- SWAPPER COLD-START MACRO-P PATH (last {window} of {total} macro-instrs; compressed) -----");
                    var path = new System.Collections.Generic.List<string>();
                    uint prev = 0xFFFFFFFFu; long rep = 0;
                    for (int k = 0; k < window; k++)
                    {
                        long idx = total - window + k;
                        uint pv = _cpu.DebugPTraceRing[(int)(idx & 8191)];
                        if (pv == prev) { rep++; continue; }
                        if (rep > 1) path.Add($"      (x{rep})");
                        path.Add($"    0x{pv:X8}");
                        prev = pv; rep = 1;
                    }
                    if (rep > 1) path.Add($"      (x{rep})");
                    // print the TAIL (path into the fatal) - most relevant - capped
                    int from = System.Math.Max(0, path.Count - 120);
                    if (from > 0) TestContext.Out.WriteLine($"    ...({from} earlier entries elided)...");
                    for (int k = from; k < path.Count; k++) TestContext.Out.WriteLine(path[k]);

                    // The decisive leaf: the reads + their memOp/resolution at the alloc-decision region.
                    coldMem.ReadObserver = coldSavedRO;
                    TestContext.Out.WriteLine($"----- CNTXTLOAD REGISTER-LOAD READS (Mpc 0o14750..0o14770 = where P/B come from): {cntxtReads.Count} -----");
                    for (int k = 0; k < cntxtReads.Count; k++) TestContext.Out.WriteLine("    " + cntxtReads[k]);
                    TestContext.Out.WriteLine("    (+0x00 word => entry P; +0x08 word => saved B / initial stack base. B==0 here IS the code-13 root cause; note the context-block ram address)");
                    TestContext.Out.WriteLine($"----- COLD-START ALLOC-DECISION READS (P in 0x08002C00..0x080034A0): {pteReads.Count} -----");
                    for (int k = 0; k < pteReads.Count; k++) TestContext.Out.WriteLine("    " + pteReads[k]);
                    TestContext.Out.WriteLine($"----- DATA-RESOLVE LOG (va/memOp/isWrite/resolved-phys) in same region: {_cpu.DataResolveLog.Count} -----");
                    for (int k = 0; k < _cpu.DataResolveLog.Count; k++) TestContext.Out.WriteLine("    " + _cpu.DataResolveLog[k]);
                    TestContext.Out.WriteLine("    (a read whose phys == va+0x420000 with value 0, where the process-seg copy is non-zero, is the DMOF/ADOM flat-resolve bug = code-13 root cause; note the memOp)");
                }
                //
                // ==== GIVE-N500-PAGES TWO-WAY TRACE [2026-08-20, Ronny: trace ALL messages both ways +
                // shared memory]. Carve: G5PAG (ND-100 @162670) evaluates the count, calls MON 61 (FIXC5)
                // to FIX ND-100 physical pages, then appends them to the shared 5MPM page-pool FREE-LIST
                // (multiport window, pool head at the CPU-datafield, via LDXTX/STATX). The swapper reads
                // that pool at seg-1 [0x080249xx]. THE PRIME SUSPECT: a Port-A (0x420000-based, ND-100
                // view) vs Port-B (0-based, ND-500 view) mismatch => SINTRAN writes the pool where the
                // swapper never reads => pool "empty" => code 13. So capture BOTH directions across the give:
                //   (A->) ND-100 writes into shared RAM via the octobus Port-A capture, retargeted to the
                //         pool/Table-A window (ram 0x440000..0x4A0000; Table-A page is ram ~0x47F000).
                //   (->B) swapper (ND-500) writes into that same window (CPU MPM WriteObserver).
                //   octobus command/doorbell log (the message channel) deltas.
                _octobus.PortACaptureLo = 0x440000u;
                _octobus.PortACaptureHi = 0x4A0000u;
                _octobus.PortACaptureNonZeroOnly = true;
                int gpPortABefore = _octobus.SnapshotPortAWrites().Count;
                var gpMem = (RetroCore.Buses.NDBus.MpmBackedMicroMemory)_cpu.Memory;
                var gpSwapWrites = new System.Collections.Generic.List<string>();
                object gpGate = new object();
                var gpSavedWO = gpMem.WriteObserver;   // restore the write-histogram observer after the give
                gpMem.WriteObserver = (view, ram, width, val) =>
                {
                    if (ram >= 0x440000u && ram < 0x4A0000u)
                        lock (gpGate) { if (gpSwapWrites.Count < 80) gpSwapWrites.Add($"ram=0x{ram:X8} w{width}=0x{val:X8} P=0x{_cpu.Regs.P:X8}"); }
                };
                var gpStn = _att.Station;
                int gpCmdBefore = gpStn.AccpCommandLog.Count;
                int gpDbwBefore = gpStn.SnapshotDoorbellWalks().Count;
                // Task #55 give-pages investigation: PC histogram + idle-skip counters for give-pages
                // (the dominant non-RTC boot cost). Locate its spin + confirm the wake is not the RTC
                // pulse (idle-skip fires but does not shorten it, like @nd-500).
                _pcHist = new System.Collections.Generic.Dictionary<uint, int>(256);
                if (_machine.Dbg_Cpu != null) { _machine.Dbg_Cpu.IdleSkipEntries = 0; _machine.Dbg_Cpu.IdleSkipPulses = 0; }
                // MICROWORD MACRO-P DECODE over give-pages (task #55 follow-up, RULE #0b): give-pages is
                // the biggest remaining full-boot cost and post-INIT-fix its behaviour is UNMEASURED. Arm
                // the microword macro-P ring + snapshot the microword tick/skip counters so afterwards we
                // can tell whether the swapper is SPINNING a tight macrocode loop (few distinct P, high
                // repeat = a busy-wait that a macrocode-level fast-forward could skip) or ADVANCING through
                // genuine page-processing (many distinct P = inherent work, like @nd-500's IPIT build).
                _cpu.DebugPTraceEnabled = true; _cpu.DebugPTraceCount = 0;
                // Arm the microword Mpc histogram around give-pages too (task #55 follow-up): the earlier
                // decode showed 3.84B microword ticks with ZERO macro-instr retirement and uSkip+=0 - a
                // microcode WAIT-loop spin OUTSIDE the SCAN_ACCP/IDLE anchors. This names the exact spin
                // addresses so we can tell if it is ACCP_WAITI/WAITO (016375/016406, extend the anchors) or
                // something else, and whether it is skippable.
                if (_att?.Station != null) _att.Station.MicrowordMpcHist = new long[16384];
                long gpUTicksBefore = _att.Station.MicrowordTickCount;
                long gpUSkipBefore = _att.Station.MicrowordIdleSkipClocks;
                // BOUNDED give-pages observation (task #55 follow-up): give-pages historically runs >90min
                // (toward the 3000-pump cap), which is far too long just to DECODE whether it spins or works.
                // Cap the observation at GpObservePumps (~300 pumps ≈ 15min) with early break on the prompt,
                // then ALWAYS dump the macro-P decode below. If the prompt never comes within the cap we still
                // learn the shape (spin vs advance) from the ring - which is the whole point.
                const int GpObservePumps = 300;
                int gpAt = ConsoleLength();
                Type("give-n500-pages 1000");
                int gp = -1;
                for (int p = 0; p < GpObservePumps; p++)
                {
                    Pump();
                    string gw = ConsoleText();
                    if (gw.Length > gpAt)
                    {
                        string gwin = gw.Substring(gpAt);
                        if (gwin.Contains("N500:") || gwin.Contains("ND-5000:")) { gp = p; break; }
                    }
                }
                LiveLog(MicroStateLine($"after give-n500-pages ({(gp >= 0 ? $"prompt back @pump{gp}" : $"no prompt in {GpObservePumps} pumps (bounded)")})"));
                // Decode the give-pages microword activity: tick/skip delta + distinct-P / top-repeat of the
                // macro-P ring (last <=8192 macro-instrs = the steady state).
                _cpu.DebugPTraceEnabled = false;
                {
                    long gpUTicks = _att.Station.MicrowordTickCount - gpUTicksBefore;
                    long gpUSkip = _att.Station.MicrowordIdleSkipClocks - gpUSkipBefore;
                    long tot = _cpu.DebugPTraceCount;
                    int win = (int)System.Math.Min(tot, 8192);
                    var pcount = new System.Collections.Generic.Dictionary<uint, int>(512);
                    for (int k = 0; k < win; k++)
                    {
                        uint pv = _cpu.DebugPTraceRing[(int)((tot - win + k) & 8191)];
                        pcount.TryGetValue(pv, out int c); pcount[pv] = c + 1;
                    }
                    uint topP = 0; int topRep = 0;
                    foreach (var kv in pcount) if (kv.Value > topRep) { topRep = kv.Value; topP = kv.Key; }
                    LiveLog($"[give-pages microword] uTicks+={gpUTicks} uSkip+={gpUSkip} macroInstrs={tot} "
                        + $"distinctP(last{win})={pcount.Count} topP=0x{topP:X8}(x{topRep}) "
                        + $"=> {(pcount.Count < 64 ? "TIGHT SPIN (macrocode busy-wait, maybe skippable)" : "WIDE (genuine page-work, inherent)")}");
                }
                // The decisive one: WHERE the give-pages microword ticks go (the spin addresses).
                DumpMicrowordMpcHistogram("give-pages", 30);
                if (_machine.Dbg_Cpu != null)
                    LiveLog($"[idle-skip counters give-pages] entries={_machine.Dbg_Cpu.IdleSkipEntries} pulses={_machine.Dbg_Cpu.IdleSkipPulses}");
                DumpPcHistogram("give-pages", 25);
                {
                    string gpTxt = ConsoleText();
                    int tailStart = System.Math.Max(0, gpTxt.Length - 240);
                    TestContext.Out.WriteLine("----- GIVE-N500-PAGES console tail: " + gpTxt.Substring(tailStart).Replace("\r", "").Replace("\n", " | "));
                }
                // ---- dump the two-way trace ----
                gpMem.WriteObserver = gpSavedWO;   // restore the histogram observer for the start-swapper phase
                TestContext.Out.WriteLine("----- GIVE-N500-PAGES TWO-WAY TRACE (ND-100 A-> writes | swapper ->B writes | octobus msgs) -----");
                var gpPortA = _octobus.SnapshotPortAWrites();
                int gpNewA = gpPortA.Count - gpPortABefore;
                TestContext.Out.WriteLine($"  ND-100 -> shared (Port-A) writes in pool/Table-A window during give: {gpNewA} new");
                // group A-> writes by 0x800-page to show WHERE SINTRAN wrote (pool free-list vs elsewhere)
                var gpApages = new System.Collections.Generic.SortedDictionary<uint, int>();
                for (int i = gpPortABefore; i < gpPortA.Count; i++)
                {
                    uint pg = gpPortA[i].Addr & 0xFFFFF800u;
                    gpApages[pg] = (gpApages.TryGetValue(pg, out int c) ? c : 0) + 1;
                }
                foreach (var kv in gpApages) TestContext.Out.WriteLine($"    A-> page 0x{kv.Key:X8}: {kv.Value} writes");
                for (int i = gpPortABefore; i < gpPortA.Count && i < gpPortABefore + 48; i++)
                    TestContext.Out.WriteLine($"    A-> ram=0x{gpPortA[i].Addr:X8} = 0x{gpPortA[i].Val:X4}");
                TestContext.Out.WriteLine($"  swapper(ND-500) -> shared writes in window: {gpSwapWrites.Count}");
                for (int i = 0; i < gpSwapWrites.Count; i++) TestContext.Out.WriteLine("    ->B " + gpSwapWrites[i]);
                TestContext.Out.WriteLine($"  octobus AccpCommandLog new: {gpStn.AccpCommandLog.Count - gpCmdBefore}");
                for (int i = gpCmdBefore; i < gpStn.AccpCommandLog.Count && i < gpCmdBefore + 40; i++)
                    TestContext.Out.WriteLine("    CMD " + gpStn.AccpCommandLog[i]);
                var gpDbw = gpStn.SnapshotDoorbellWalks();
                TestContext.Out.WriteLine($"  octobus doorbell walks new: {gpDbw.Count - gpDbwBefore}");
                for (int i = gpDbwBefore; i < gpDbw.Count && i < gpDbwBefore + 20; i++)
                    TestContext.Out.WriteLine("    DBW " + gpDbw[i]);

                // 3) SET-ND-500-AVAILABLE (last step of the documented bring-up). Makes the ND-500 available
                // for use once the swapper is started + pages given.
                int sa = TypeThenExpect("set-nd-500-available", 3_000, "N500:", "ND-5000:");
                LiveLog(MicroStateLine($"after SET-ND-500-AVAILABLE ({(sa >= 0 ? "prompt back" : "STALL/no prompt")})"));

                // CAPPED start-swapper (2026-08-18): do NOT wait 3000 pumps for the prompt. RUNSW does
                // build-message -> send+WAIT (no "OK", no output of its own); the ONLY completion signal
                // is nd-500-mon re-printing the prompt, and that is GATED on the ND-500 answering the
                // start message (carved: FUNCS-memconfig-reserve.ASM:3009 RUNSW + FUNCS common pattern).
                // Now that the MMS fix lets the swapper actually run, waiting on the console prompt is the
                // WRONG signal - it hangs silently if the swapper does not answer, and even on success it
                // only means "start message answered", not "the swapper MON round-trip works". So: issue
                // start-swapper with a SHORT prompt wait, then OBSERVE THE MAILBOX/BRIDGE directly - the
                // swapper's MON call (bridge.Calls), real SINTRAN's answer (bridge.Restarts), and P
                // resuming - breaking as soon as one full round-trip completes.
                // PIA TRUTH CAPTURE (2026-08-18): the swapper hangs at DUMMY (0o103) on a privileged dctsb
                // because PIA (MIC,STS bit 1) is clear. PIA is RE-DERIVED by CNTXTLOAD's tail (microwords
                // 0o15074..0o15102) from a DOMAIN-INFO-TABLE byte at DPA+0x48. This ReadObserver captures
                // EXACTLY which address the microcode reads for pcb_pia and what value it gets during the
                // swapper's context load - the ground truth for WHY PIA ends up clear (wrong address vs
                // byte-genuinely-zero). Set here (the earlier MICFU ReadObserver has self-nulled by now).
                var mmPia = (RetroCore.Buses.NDBus.MpmBackedMicroMemory)_cpu.Memory;
                var piaReads = new System.Collections.Generic.List<string>();
                mmPia.ReadObserver = (view, ram, width, val) =>
                {
                    ushort mpc = _cpu.State.Mpc;
                    if (mpc >= 0x1A3C && mpc <= 0x1A42 && piaReads.Count < 30)   // 0o15074..0o15102
                        piaReads.Add($"  PIA-derive rd @Mpc=0o{Convert.ToString(mpc, 8)} view=0x{view:X8} ram=0x{ram:X8} w{width} => 0x{val:X8} (bit0={val & 1})");
                };

                // Swapper was ALREADY started above (corrected order). Re-issuing start-swapper would restart
                // it; instead issue a harmless STATUS to re-prompt, then run the observe loop + descriptor
                // probe below on the POST-GIVE state (did the give seed the pool now that the swapper is up?).
                int ss = TypeThenExpect("status", 150, "N500:", "ND-5000:");
                LiveLog(MicroStateLine($"after status (post-give observe) ({(ss >= 0 ? "prompt back" : "no prompt")})"));

                // Bounded observe window: watch the swapper's MON round-trip through REAL SINTRAN, AND
                // track P PROGRESSION so we can tell a swapper that is progressing (P range grows) from one
                // stuck in a livelock (P cycles in a tiny range). The 2026-08-18 run showed the swapper runs
                // real code (P=0x08000164, no crash) but made NO MON call in 800 pumps - this measures
                // whether it is advancing toward a MON or looping before one.
                var obsAtt = _att as Nd5000MicrocodeCpuAttachment;
                var obsBr = obsAtt?.Bridge;
                int lastCalls = obsBr?.Calls ?? 0, lastRestarts = obsBr?.Restarts ?? 0;
                string roundTrip = "no MON call observed";
                uint minP = uint.MaxValue, maxP = 0;
                var distinctP = new System.Collections.Generic.HashSet<uint>();
                // RESUME-PAST-ANNOUNCE tracking (2026-08-21): the FIRST round-trip lands the swapper at
                // its announce (savedP 0x08008255). To prove it RESUMES rather than parks there, keep
                // observing after the first restart and record the P progression that happens AFTER it -
                // a new/higher P and especially a SECOND MON round-trip are the proof of forward motion.
                int firstRoundTripPump = -1;
                uint postResumeMinP = uint.MaxValue, postResumeMaxP = 0;
                var postResumeDistinctP = new System.Collections.Generic.HashSet<uint>();
                const uint AnnounceP = 0x08008255u;   // swapper's LNEWSWAP announce savedP
                bool sawResumePastAnnounce = false;
                // (Live log already opened at BOOT+SETUP start; observe just appends so setup milestones survive.)
                LiveLog($"===== OBSERVE PHASE start: {PostStartSwapperPumps} pumps, announce=0x{AnnounceP:X8} =====");
                var swObs = System.Diagnostics.Stopwatch.StartNew();
                long obsPumpsStart = _totalPumps;
                for (int p = 0; p < PostStartSwapperPumps; p++)
                {
                    Pump();
                    uint pc = _cpu.Regs.P;
                    if (pc < minP) minP = pc;
                    if (pc > maxP) maxP = pc;
                    if (distinctP.Count < 4096) distinctP.Add(pc);
                    // Once the first round-trip has happened, accumulate the AFTER-announce P set so we can
                    // tell "parked at the announce" (post-resume set collapses to {AnnounceP}) from
                    // "resumed" (post-resume set contains addresses other than the announce neighborhood).
                    if (firstRoundTripPump >= 0)
                    {
                        if (pc < postResumeMinP) postResumeMinP = pc;
                        if (pc > postResumeMaxP) postResumeMaxP = pc;
                        if (postResumeDistinctP.Count < 4096) postResumeDistinctP.Add(pc);
                        if (pc != AnnounceP && (pc < AnnounceP - 0x40 || pc > AnnounceP + 0x40)) sawResumePastAnnounce = true;
                    }
                    // EARLY EXIT (2026-08-21): once the swapper has moved to code well away from the
                    // announce, the resume is proven - stop observing rather than run the whole window
                    // slowly (each post-resume pump does real ~3s work). The verdict block below reports it.
                    if (sawResumePastAnnounce)
                    {
                        LiveLog($"  [obs pump {p}] RESUME PROVEN: P=0x{pc:X8} moved past the announce - stopping observe early");
                        break;
                    }
                    // Live per-pump state (small window now, so print EVERY pump - external tail sees motion).
                    LiveLog($"  [obs pump {p}] P=0x{pc:X8} Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)} "
                        + $"stopped={_cpu.State.Stopped} distinctP={distinctP.Count} range=[0x{minP:X8}..0x{maxP:X8}]"
                        + (obsBr != null ? $" Calls={obsBr.Calls} Restarts={obsBr.Restarts} RP={obsBr.RestartPending}" : ""));
                    if (obsBr == null) continue;
                    if (obsBr.Calls != lastCalls)
                    {
                        LiveLog($"  [obs pump {p}] swapper MON call: bridge.Calls={obsBr.Calls} "
                            + $"P=0x{pc:X8} Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)}");
                        lastCalls = obsBr.Calls;
                    }
                    if (obsBr.Restarts != lastRestarts)
                    {
                        LiveLog($"  [obs pump {p}] REAL SINTRAN answered + restart applied: "
                            + $"bridge.Restarts={obsBr.Restarts} RestartPending={obsBr.RestartPending} P=0x{pc:X8}");
                        lastRestarts = obsBr.Restarts;
                        roundTrip = $"ROUND-TRIP COMPLETE (Calls={obsBr.Calls} Restarts={obsBr.Restarts})";
                        if (firstRoundTripPump < 0)
                        {
                            // First round-trip = reached the announce. Mark it and KEEP GOING to see resume.
                            firstRoundTripPump = p;
                            LiveLog($"  [obs pump {p}] first round-trip (announce) reached - continuing to watch for RESUME past 0x{AnnounceP:X8}");
                        }
                        else
                        {
                            // A SECOND round-trip = the swapper resumed, ran forward, and made ANOTHER MON
                            // call. That is unambiguous forward progress; stop early on this milestone.
                            LiveLog($"  [obs pump {p}] SECOND MON round-trip - swapper RESUMED past the announce and progressed");
                            sawResumePastAnnounce = true;
                            break;
                        }
                    }
                }
                swObs.Stop();
                long obsPumps = _totalPumps - obsPumpsStart;
                TestContext.Out.WriteLine($"----- PHASE TIMING: swapper observe = {swObs.Elapsed.TotalSeconds:F1}s "
                    + $"in {obsPumps} pumps = {(obsPumps > 0 ? swObs.Elapsed.TotalMilliseconds / obsPumps : 0):F0} ms/pump "
                    + $"(each pump = {BatchCycles} ND-100 instr + up to 64 microwords/RTC-clock) -----");
                LiveLog($"----- SWAPPER MON ROUND-TRIP: {roundTrip} -----");
                LiveLog($"----- SWAPPER P PROGRESSION: distinctP={distinctP.Count} "
                    + $"range=[0x{minP:X8}..0x{maxP:X8}] span={maxP - minP} bytes "
                    + $"(tiny span+few distinct = LIVELOCK; wide = progressing/idle-wait) -----");
                // RESUME-PAST-ANNOUNCE verdict (2026-08-21): the decisive check that the INIT B-latch fix
                // not only REACHES the announce but lets the swapper RESUME and keep running.
                if (firstRoundTripPump < 0)
                {
                    LiveLog("----- SWAPPER RESUME: NO round-trip observed - swapper did not even reach the announce -----");
                }
                else
                {
                    LiveLog($"----- SWAPPER RESUME: first round-trip at obs pump {firstRoundTripPump}; "
                        + $"post-resume distinctP={postResumeDistinctP.Count} range=[0x{postResumeMinP:X8}..0x{postResumeMaxP:X8}]; "
                        + $"resumed-past-announce={sawResumePastAnnounce} "
                        + $"({(sawResumePastAnnounce ? "PROGRESSED past 0x08008255" : "PARKED at the announce")}) -----");
                }

                // STALL DIAGNOSIS (2026-08-18): if P is frozen (livelock), step the microword CPU DIRECTLY
                // and log the microword loop + the memory it reads. distinctMpc small + a repeated read of
                // one cell = a WAIT LOOP spinning on a data value that never changes; distinctMpc large or a
                // fault = the macro instruction failing to retire. This is the decisive why-is-it-stuck data.
                if (distinctP.Count <= 2 && _cpu.State.Stopped == 0)
                {
                    uint stallP = _cpu.Regs.P;
                    TestContext.Out.WriteLine($"----- STALL TRACE @P=0x{stallP:X8}: stepping 500 microwords directly -----");
                    var mm = (RetroCore.Buses.NDBus.MpmBackedMicroMemory)_cpu.Memory;
                    var reads = new System.Collections.Generic.List<string>();
                    mm.ReadObserver = (view, ram, width, val) =>
                    {
                        if (reads.Count < 40)
                            reads.Add($"  rd view=0x{view:X8} w{width} => 0x{val:X8} @Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)} P=0x{_cpu.Regs.P:X8}");
                    };
                    var mpcSeq = new System.Collections.Generic.List<ushort>();
                    var distinctMpc = new System.Collections.Generic.HashSet<ushort>();
                    var pSeq = new System.Collections.Generic.HashSet<uint>();
                    string stallEnd = "ran 500 steps";

                    // FULL PER-MICROWORD DETAIL for exactly these 500 steps (Ronny: "log all
                    // details"). The Mpc cycle + first-40-reads above say WHERE it is looping; this
                    // says WHAT each microword did to the registers - control-store address with its
                    // .LABE label, the decoded word, and every changed register.
                    //
                    // WINDOWED ON PURPOSE. A full microword trace of a SINTRAN boot is millions of
                    // ticks (the cold start alone is 62,850 and produced a 4.4 MB file). Attaching it
                    // to the stall block keeps it bounded to 500 words and puts it precisely where the
                    // question is. Verbose is ON: a spin loop is mostly words that change nothing, and
                    // in deltas-only mode a tight wait loop prints almost nothing at all - which reads
                    // as "no detail available" rather than "it is spinning".
                    string stallTracePath = Path.Combine(
                        Path.GetDirectoryName(LiveLogPath) ?? ".",
                        $"microword-stall-trace-P{stallP:X8}.txt");
                    RetroCore.CPU.Microcode.ND5000UC.MicroStateTrace stallTrace = null;
                    try
                    {
                        stallTrace = RetroCore.CPU.Microcode.ND5000UC.MicroStateTrace.ToFile(
                            stallTracePath, MicrocodeLabelPathOrNull());
                        stallTrace.Verbose = true;
                        _cpu.StateTrace = stallTrace;
                        TestContext.Out.WriteLine($"  STALL: per-microword trace -> {stallTracePath}");
                    }
                    catch (Exception ex)
                    {
                        // Say so rather than leaving a silently-missing trace to look like "nothing
                        // happened" - a diagnostic that fails quietly is worse than none.
                        TestContext.Out.WriteLine($"  STALL: per-microword trace NOT armed: {ex.GetType().Name}: {ex.Message}");
                    }

                    for (int t = 0; t < 500 && _cpu.State.Stopped == 0; t++)
                    {
                        mpcSeq.Add(_cpu.State.Mpc);
                        distinctMpc.Add(_cpu.State.Mpc);
                        pSeq.Add(_cpu.Regs.P);
                        try { _cpu.Tick(); }
                        catch (Exception ex) { stallEnd = $"THREW at step {t}: {ex.GetType().Name}: {ex.Message}"; break; }
                    }
                    mm.ReadObserver = null;
                    if (stallTrace != null)
                    {
                        _cpu.StateTrace = null;   // detach BEFORE disposing, or a later tick writes to a closed file
                        TestContext.Out.WriteLine($"  STALL: trace wrote {stallTrace.Lines} lines over {stallTrace.Ticks} ticks");
                        stallTrace.Flush();
                        stallTrace.Dispose();
                    }
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < mpcSeq.Count && i < 60; i++) sb.Append($"{Convert.ToString(mpcSeq[i], 8)} ");
                    TestContext.Out.WriteLine($"  STALL: {stallEnd}; distinctMpc={distinctMpc.Count} distinctP={pSeq.Count} "
                        + $"finalP=0x{_cpu.Regs.P:X8} Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)}");
                    TestContext.Out.WriteLine($"  Mpc cycle (first 60): {sb}");
                    for (int i = 0; i < reads.Count; i++) TestContext.Out.WriteLine(reads[i]);
                }

                // PIA TRUTH DUMP (2026-08-18): the ground truth for the DUMMY hang - what the microcode
                // actually read for pcb_pia, the resulting MIC,STS bit 1, and the byte at DPA+0x48 now.
                mmPia.ReadObserver = null;
                TestContext.Out.WriteLine("----- PIA TRUTH -----");
                uint micSts = _cpu.Regs.MicSts;
                uint dpa = _cpu.Regs.Dpa;
                TestContext.Out.WriteLine($"  MIC,STS=0x{micSts:X8} -> PIA(bit1)={(micSts >> 1) & 1}  (0 = privileged instrs ILLEG->DUMMY hang)");
                // WARNING: this LIVE Regs.Dpa is STALE SCRATCH - Regs.Dpa is reused for direct-literal
                // operands (ExecuteBody "Regs.Dpa = literal"), so sampled here it is a leftover OPERAND
                // (typically a virtual seg-1 value), NOT the DIT pointer used at context load. It is
                // printed only for reference; DO NOT reason about pcb_pia from it. The AUTHORITATIVE
                // addresses are the `piaReads` below, captured AT microwords 0o15074..0o15102.
                TestContext.Out.WriteLine($"  Regs.Dpa=0x{dpa:X8} (STALE scratch - ignore; see piaReads below for the real read)");
                TestContext.Out.WriteLine($"  IMM roots: PSTP=0x{_cpu.Regs.Imm[0]:X8} PS=0x{_cpu.Regs.Imm[5]:X8} DOM=0x{_cpu.Regs.Imm[7]:X8}");
                // The captured context-load reads ARE the ground truth. CONFIRMED 2026-08-19: the boot runs
                // portBZeroBasedMpm=true, so the microcode's DIT reads (small VIEW addresses like 0xC8) are
                // IN the 5MPM window and resolve to SHARED DeviceRAM (view 0xC8 -> ram 0x4200C8) - the SAME
                // backing SINTRAN writes, NOT the CPU-private local array and NOT flat physical 0xC8. So
                // pcb_pia genuinely reads 0 from shared memory: SINTRAN did not set the swapper's domain-0
                // pcb_pia at ND-500 physical 0x80/+0x48. The observer logs both view and ram addresses.
                TestContext.Out.WriteLine($"  PIA-derive reads captured during context load (Mpc 0o15074..0o15102): {piaReads.Count}");
                for (int i = 0; i < piaReads.Count; i++) TestContext.Out.WriteLine(piaReads[i]);
                const uint MemSize = 8u * 1024u * 1024u;   // Port-B physical array size - guard OOB reads
                // Direct dump of the shared DeviceRAM DIT cell for domain 0 (ND-500 physical 0x80): pcb_pia
                // sits at view 0xC8. Read it through the SAME view the microcode uses (mmPia resolves the
                // window to DeviceRAM 0x4200C8). This is the byte CNTXTLOAD re-derives PIA from.
                const uint KernelDitPiaView = 0x80u + 0x48u;   // domain-0 DIT base 0x80 + pcb_pia offset 0x48 = 0xC8
                uint piaByte = mmPia.Read(KernelDitPiaView, 1);
                TestContext.Out.WriteLine($"  byte @ domain-0 DIT view 0x{KernelDitPiaView:X2} (shared DeviceRAM 0x4200C8) = 0x{piaByte:X2} (bit0={piaByte & 1})  <- what CNTXTLOAD re-derives PIA from");
                // Scan for ANY byte with bit0 set at 0x48/0xC8 offsets within pages 0..0x10 (where the DIT
                // physically is), to see WHERE the swapper's pcb_pia actually sits vs where DPA points.
                TestContext.Out.WriteLine("  scan for pcb_pia (bit0 set) at view offsets 0x48/0xC8 within physical pages 0..0x10:");
                for (uint pg = 0; pg <= 0x10; pg++)
                {
                    uint a1 = (pg << 11) + 0xC8;
                    uint a2 = (pg << 11) + 0x48;
                    if (a1 >= MemSize || a2 >= MemSize) continue;
                    uint v1 = mmPia.Read(a1, 1), v2 = mmPia.Read(a2, 1);
                    if ((v1 & 1) != 0 || (v2 & 1) != 0)
                        TestContext.Out.WriteLine($"    page0x{pg:X}: +0xC8=0x{v1:X2}(bit0={v1 & 1}) +0x48=0x{v2:X2}(bit0={v2 & 1})");
                }

                // ---- DIT CANDIDATE COMPARISON (2026-08-19): flat-physical vs process-segment ----
                // The B30 microcode reads pcb_pia at FLAT physical DPA = CED*256 + 0xC8 (RD,PHYS, no MMS) -
                // carve-confirmed 0o12043 DPA:=BM07(0x80)+CED*256, 0o15075 MARG=0x48. That coincides with the
                // process-segment DIT (where the MMS reads the swapper's caps) ONLY IF the domain-0 process
                // segment is physically based at 0. Our boot placed it at PFN 0xE8 (PS=3). So dump BOTH DIT
                // candidates and check pcb_pia at each - this decides whether the swapper wrote pcb_pia to the
                // PROCESS-SEGMENT DIT (=> the real bug is process-seg-must-be-phys-0 / base mismatch) or NOWHERE
                // (=> OS must seed pcb_pia at flat physical 0xC8, as NDIX kpcbinit does).
                TestContext.Out.WriteLine("----- DIT CANDIDATE COMPARISON (flat-physical vs process-segment) -----");
                // (1) Flat physical domain-0 DIT at ND-500 phys 0 (view 0x0): caps@0x0, data caps@0x40, pcb_pia@0xC8.
                DumpMpm(0x420000, 0x68, "flat-phys domain-0 DIT (view 0x0..0xD0)");
                TestContext.Out.WriteLine($"  flat pcb_pia @view0xC8 (ram 0x4200C8) = 0x{mmPia.Read(0xC8u, 1):X2} (bit0={mmPia.Read(0xC8u, 1) & 1})");
                // (2) Process-segment DIT: resolve PSTP -> PS -> PST[PS] -> PFN -> physical base, dynamically.
                uint psNum = _cpu.Regs.Imm[5];             // process segment number (observed = 3)
                uint pstpPg = _cpu.Regs.Imm[0];            // PSTP (observed = 0x74)
                uint pstView = pstpPg << 11;               // PST byte view (0x3A000)
                uint psteView = pstView + psNum * 4u;      // PST[PS] entry
                uint pste = (psteView + 4u <= MemSize) ? mmPia.Read(psteView, 4) : 0u;
                uint pfn = pste & 0x1FFFFFu;               // low bits = PFN (mask off the 0x40000000 present bit)
                uint procSegView = pfn << 11;              // process-segment physical base, as a window view
                TestContext.Out.WriteLine($"  PSTP=0x{pstpPg:X} PS={psNum} => PST[{psNum}]@view0x{psteView:X}=0x{pste:X8} => PFN=0x{pfn:X} procSegView=0x{procSegView:X} (ram 0x{procSegView + 0x420000u:X8})");
                if (procSegView + 0xD0u <= MemSize)
                {
                    DumpMpm(procSegView + 0x420000u, 0x68, $"process-seg DIT PFN 0x{pfn:X} (view 0x{procSegView:X}..+0xD0)");
                    uint procPia = mmPia.Read(procSegView + 0xC8u, 1);
                    TestContext.Out.WriteLine($"  process-seg pcb_pia @view0x{procSegView + 0xC8u:X} (ram 0x{procSegView + 0xC8u + 0x420000u:X8}) = 0x{procPia:X2} (bit0={procPia & 1})  <- did the swapper write PIA to the PROCESS-SEG DIT?");
                }
                else
                {
                    TestContext.Out.WriteLine($"  process-seg view 0x{procSegView:X} is out of the {MemSize / 1024}KB window - not dumped");
                }

                TestContext.Out.WriteLine($"----- total pumps this drive: {_totalPumps} -----");
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine($"----- microword CPU FAULTED during the ND-500 drive: {ex.GetType().Name}: {ex.Message} -----");
                LiveLog(MicroStateLine("at fault"));
            }

            TestContext.Out.WriteLine("----- CONSOLE (tail) -----");
            string txt = ConsoleText();
            TestContext.Out.WriteLine(txt.Substring(Math.Max(0, txt.Length - 2000)));

            // GROUND TRUTH on the CS-load (2026-08-11): do NOT infer load success from console
            // markers - the drive's 'ND-5000:' marker also matches inside the timeout banner. The
            // station's own exchange log carries the CMWWC/DUCS-ARM lines with the actual checksum
            // (SigmaR25) and the staged cs[0..7] words, so we can see whether the load agreed with
            // itself or the block changed between DMA-in and read-back.
            TestContext.Out.WriteLine("----- ACCP exchange log (CS-load / checksum) -----");
            string[] xlog = _att.Station.SnapshotAccpExchangeLog();
            TestContext.Out.WriteLine($"(exchange log has {xlog.Length} entries)");
            for (int i = 0; i < xlog.Length; i++)
                TestContext.Out.WriteLine("  XLOG " + xlog[i]);

            // MAILBOX-ACTIVATION probe (2026-08-11): the started microcode never wrote MPM (0 writes),
            // so it never walked the ex-queue. OnMpmActivationWrite only rings the doorbell when
            // SINTRAN's X5ACT zero-write hits OUR configured cell (ExtBlockBase + 0x0A). If SINTRAN
            // places its mailbox elsewhere in the window, the addresses mismatch and the CPU is never
            // woken. Dump our cell vs every zero-write SINTRAN actually made in the window.
            uint ext = _att.Station.ExtBlockBase;
            uint header = ext >= 0x100 ? ext - 0x100 : ext; // header = extBlock - cpu*256 (cpu=1)
            TestContext.Out.WriteLine($"----- MAILBOX ACTIVATION: header=0x{header:X8} ExtBlockBase=0x{ext:X8} => X5ACT cell=0x{ext + 0x0A:X8} -----");
            var cands = _att.Station.SnapshotActivationCandidates();
            TestContext.Out.WriteLine($"(post-boot: SINTRAN made {cands.Count} zero-writes in the MPM window)");

            // (a) The X5ACT SIGNATURE is a 0xFFFF->0 transition (wasMinusOne=True). Show ONLY those -
            // a 0-over-0 zeroing pass (wasMinusOne=False) is buffer init, not a doorbell.
            int minusOne = 0;
            for (int i = 0; i < cands.Count; i++)
                if (cands[i].WasMinusOne)
                {
                    minusOne++;
                    if (minusOne <= 30)
                        TestContext.Out.WriteLine($"  X5ACT-SIG 0x{cands[i].Addr:X8}"
                            + (cands[i].Addr == ext + 0x0A ? "   <== MATCHES our X5ACT cell" : ""));
                }
            TestContext.Out.WriteLine($"(of those, {minusOne} were 0xFFFF->0 X5ACT-signature writes)");

            // (b) coarse histogram: distinct 0x1000-page prefixes touched by the zero-writes.
            var pages = new System.Collections.Generic.SortedDictionary<uint, int>();
            for (int i = 0; i < cands.Count; i++)
            {
                uint page = cands[i].Addr & 0xFFFFF000u;
                pages[page] = (pages.TryGetValue(page, out int c) ? c : 0) + 1;
            }
            TestContext.Out.WriteLine("  zero-write pages: " + string.Join(", ",
                new System.Collections.Generic.List<string>(PagesToStrings(pages))));

            // (c) MPM CONTENTS at OUR mailbox region - did SINTRAN actually build a mailbox here?
            //     header words: X5SEM@0, X5HEN@3, X5FYL@4, X5MXF@5, X5FIF@6-7; ext block (+0x100):
            //     X5BEX@0-1, X5CPU@4, X5ACT@5(byte 0x0A), X5PRO@6.
            DumpMpm(header, 16, "MPM @ our mailbox HEADER");
            DumpMpm(ext, 16, "MPM @ our mailbox EXT BLOCK");

            // Where SINTRAN's post-boot zero-writes actually cluster (0xC03000/0xC06000/0xC1D000) - is
            // THAT where SINTRAN put the real per-CPU mailbox/activation (vs our START_MESS 0x428800)?
            // If these show mailbox structure (X5BEX/X5ACT/N5STA), our derived base is the wrong one.
            DumpMpm(0x00C03000u, 16, "MPM @ SINTRAN cluster 0xC03000");
            DumpMpm(0x00C06000u, 16, "MPM @ SINTRAN cluster 0xC06000");
            DumpMpm(0x00C1D000u, 16, "MPM @ SINTRAN cluster 0xC1D000");

            // PORT-A/B VERIFY: X5BEX (ext word 0) is the message-chain head. The ext block dump shows
            // X5BEX=0xBE30. If SINTRAN uses ND-500 0-based (window-relative) pointers, the message is at
            // window-base + 0xBE30 = 0x42BE30; a valid message there (LINK, N5STA, MICFU) confirms the
            // Port-A(0x420000)/Port-B(0-based) mismatch. Message offsets (halfwords): LINK@0(word),
            // N5STA@2, X5CPU@4, MICFU@6.
            uint x5bex = (uint)((_octobus.DeviceRAM.Read(ext) << 24) | (_octobus.DeviceRAM.Read(ext + 1) << 16)
                | (_octobus.DeviceRAM.Read(ext + 2) << 8) | _octobus.DeviceRAM.Read(ext + 3));
            TestContext.Out.WriteLine($"----- PORT-A/B: X5BEX(ext word0)=0x{x5bex:X8}; window-relative -> 0x{0x420000u + (x5bex & 0xFFFFF):X8} -----");
            if (x5bex != 0 && x5bex != 0xFFFFFFFF)
            {
                uint msg = 0x420000u + (x5bex & 0x000FFFFFu);
                DumpStopRecord(msg, "X5BEX head");
                // FOLLOW THE CHAIN: X5BEX's node is often a free/sentinel head (N5STA=0) whose LINK
                // (halfwords 0-1, a word) points at the actually-queued message. The swapper stop at
                // P=0x08000004 writes its stop-record there. Decode that block too.
                uint link = ReadWord(msg);
                if (link != 0 && (link & 0xFFFF) != 0xFFFF)
                    DumpStopRecord(0x420000u + (link & 0x000FFFFFu), "X5BEX->LINK");
            }
            // The mailbox HEADER's X5FIF (word 6 = 0x8D30 this run) also names a message slot; decode it
            // directly in case the queued stop-record is reached through the header, not X5BEX.
            uint x5fif = ReadWord(header + 6u * 2u);
            if (x5fif != 0 && (x5fif & 0xFFFF) != 0xFFFF)
                DumpStopRecord(0x420000u + (x5fif & 0x000FFFFFu), "header X5FIF");

            // (d) The microcode idle loop finds the mailbox through its SRF COMM BLOCK, not START_MESS
            // directly - MailboxIdleTests set srf[0x40F]=ext block, srf[0x402]=ring base, srf[0x401]=
            // capacity, srf[0x406]=0, srf[0x40B]=0xFFFFFFFF by hand. Those are populated by the microcode's
            // INIT (microword 0). The probe forces Mpc=IdleAddress at build and STAMIC0 only WAKES the CPU,
            // so INIT may never run and the comm block may be all-zero -> the poll targets garbage. Measure it.
            var srf = _cpu.Regs.Srf;
            TestContext.Out.WriteLine("----- microcode SRF comm block (INIT-populated) -----");
            TestContext.Out.WriteLine(
                $"  srf[0x40F](extblk)=0x{srf[0x40F]:X8} srf[0x402](ring)=0x{srf[0x402]:X8} "
                + $"srf[0x401](cap)=0x{srf[0x401]:X8} srf[0x406]=0x{srf[0x406]:X8} srf[0x40B]=0x{srf[0x40B]:X8}");
            TestContext.Out.WriteLine($"  modus: last D,SPEC,MOD write=0x{_cpu.Regs.Access.LastModWrite:X8} "
                + $"AccpTrap(bit11)={_cpu.Regs.Access.AccpTrap}");

            // MON-CALL / ANSWER SEAM (2026-08-17): the swapper's MON 377B parks the microword CPU
            // (Stopped=1, no fault). The CPU model routes the seg-31 CALL to the bridge, which hands it
            // to the servicer; the servicer writes the MOCALL answer-in-place to its OWN
            // ActiveProcessMessageAddress. If that address is NOT the 0x8D30 message the microcode
            // claimed (which the stop-record dump showed still N5STA=WAITING), the answer + GIVEINT miss
            // the cell SINTRAN is waiting on. Dump the bridge call log + the servicer's answer target so
            // we can compare it directly to 0x428D30.
            var microAtt = _att as Nd5000MicrocodeCpuAttachment;
            if (microAtt != null)
            {
                var br = microAtt.Bridge;
                var sv = microAtt.Station.Servicer;
                TestContext.Out.WriteLine("----- MON-CALL SEAM -----");
                TestContext.Out.WriteLine($"  bridge.Calls={br.Calls} bridge.Restarts={br.Restarts} RestartPending={br.RestartPending}");
                for (int i = 0; i < br.MonCallLog.Count; i++)
                    TestContext.Out.WriteLine("  MONLOG " + br.MonCallLog[i]);
                TestContext.Out.WriteLine(
                    $"  servicer: LastAnswerMonNumber=0o{Convert.ToString(sv.LastAnswerMonNumber, 8)} "
                    + $"LastProcessedMessageAddress=0x{sv.LastProcessedMessageAddress:X8} "
                    + $"ActiveProcessMessageAddress=0x{sv.ActiveProcessMessageAddress:X8} "
                    + $"LastAnswerSavedP=0x{sv.LastAnswerSavedP:X8} LastAnswerSwpfu={sv.LastAnswerSwpfu}");
                // srf[ADR_MESS=0o2000] (=0x400) holds the RUNNING process's activation message address -
                // the cell the microcode answers in-place at MSG_END (pseudocode 015176/017414). In the
                // microword lane the servicer's ActiveProcessMessageAddress is 0 (the start was claimed by
                // the microcode's IDLE poll, not the servicer's ProcessChain), so the MON stop is declined.
                // Dump ADR_MESS and decode the header it points at so we can wire the answer to the right
                // message (and learn its address FORM: view byte / ram / word). [MON message-linkage 2026-08-20]
                uint adrMess = _cpu.Regs.Srf[0x400];
                uint adrMsgme = _cpu.Regs.Srf[0x401];
                TestContext.Out.WriteLine($"  CPU srf[ADR_MESS=0o2000]=0x{adrMess:X8} srf[0o2001]=0x{adrMsgme:X8}");
                uint amView = adrMess & 0xFFFFFFu;
                uint amRam = 0x420000u + amView;
                if (amRam >= 0x420000u && amRam < 0xC20000u)
                {
                    // Header offsets (bytes): N5STA @ HW2=+4, MICFU @ HW6=+0xC, STOPR @ HW9=+0x12.
                    ushort n5sta = ReadHalf(amRam + 4u);
                    ushort micfu = ReadHalf(amRam + 0xCu);
                    ushort stopr = ReadHalf(amRam + 0x12u);
                    TestContext.Out.WriteLine($"  ADR_MESS as view 0x{amView:X} => ram 0x{amRam:X8}: N5STA=0x{n5sta:X4} MICFU=0x{micfu:X4} STOPR=0x{stopr:X4}");
                }
                else
                {
                    TestContext.Out.WriteLine($"  ADR_MESS view 0x{amView:X} (ram 0x{amRam:X8}) is OUTSIDE the DeviceRAM window - address form is NOT a Port-B view byte address");
                }

                // CALLG DECODE CHECK [2026-08-20]: the swapper's first MON 377B decoded as argc=2
                // arg[0]=0x427 (-> SWPFU=0x427 -> SINTRAN ESWPFATAL "Fatal error from Swapper"), but the
                // carved announce is argc=4 arg[0]=1 (SWPFU=1 = LNEWSWAP). Dump the RAW CALLG instruction
                // bytes to see the real argcount specifier + arg specifiers - decides "argc-decode bug"
                // vs "swapper genuinely made a different MON". The error names the CALLG at P=0x08000677,
                // returning to 0x08000687. Program-translate that VA through the seg-1 PROGRAM capability
                // at the CORRECT process-segment DIT base (NOT flat 0).
                {
                    uint pstp = _cpu.Regs.Imm[0];           // MM,PSTP
                    uint ps = _cpu.Regs.Imm[5];             // MM,PS
                    uint pstView = pstp << 11;
                    uint procPste = ReadWord(0x420000u + pstView + ps * 4u);
                    uint procPfn = procPste & 0x3FFFFFFFu;
                    uint procMode = procPste >> 30;
                    uint ditView = procMode == 0 ? (procPfn << 11)
                        : procMode == 1 ? ((ReadWord(0x420000u + (procPfn << 11)) & 0x3FFFFFFFu) << 11)
                        : 0u;
                    uint callgVa = 0x08000677u;
                    uint seg = (callgVa >> 27) & 0x1F;
                    uint l2 = (callgVa >> 11) & 0x1FF;
                    uint off = callgVa & 0x7FFu;
                    ushort progCap = ReadHalf(0x420000u + ditView + seg * 2u);
                    uint psn = (uint)(progCap & 0x1FFF);
                    uint pste = ReadWord(0x420000u + pstView + psn * 4u);
                    uint pfn = pste & 0x3FFFFFFFu; uint mode = pste >> 30;
                    uint codeRam = 0;
                    if (mode == 1) { uint pte = ReadWord(0x420000u + (pfn << 11) + l2 * 4u); codeRam = 0x420000u + ((pte & 0x3FFFFFFFu) << 11) + off; }
                    TestContext.Out.WriteLine($"----- CALLG DECODE: va=0x{callgVa:X8} ditView=0x{ditView:X} progCap[seg{seg}]=0x{progCap:X4} PSN={psn} mode={mode} => codeRam=0x{codeRam:X8}");
                    if (codeRam >= 0x420000u && codeRam + 32u < 0xC20000u)
                    {
                        StringBuilder sbc = new StringBuilder("  CALLG bytes @0x08000677 (opcode, 4-byte target, argcount spec, arg specs...): ");
                        for (uint i = 0; i < 24; i++) sbc.Append(_octobus.DeviceRAM.Read(codeRam + i).ToString("X2")).Append(' ');
                        TestContext.Out.WriteLine(sbc.ToString().TrimEnd());
                    }
                }
                // WHY STOPPED (2026-08-17): none of the CpuND5000UC Stopped=1 sites fired - the MON park
                // needs bridge.Calls>0 (it is 0), and word.Stop is clear at 0o14651. So the STATION's
                // ServiceMicrocodeOnClock caught a microword EXCEPTION, set Stopped=1 and logged a
                // "MICROWORD FAULT" line that LogLevel.Error SUPPRESSED. Surface the swallowed fault - it
                // is the real stop cause (an unimplemented microword / CPU gap, or a memory fault at P).
                var stn = microAtt.Station;
                TestContext.Out.WriteLine("----- MICROWORD STOP CAUSE -----");
                TestContext.Out.WriteLine(
                    "  station.LastMicrocodeError = "
                    + (stn.LastMicrocodeError == null ? "(none)"
                       : stn.LastMicrocodeError.GetType().Name + ": " + stn.LastMicrocodeError.Message)
                    + $" @Mpc=0o{Convert.ToString(stn.LastMicrocodeErrorMpc, 8)}");
                // STACK TRACE of the swallowed fault [2026-08-20]: the replay proves the DATA translation
                // for the fault EAs resolves in-window, so the throw must be an UNtranslated read elsewhere.
                // The stack trace names the exact CpuND5000UC.cs line, ending the guessing.
                if (stn.LastMicrocodeError != null)
                    TestContext.Out.WriteLine("  FAULT STACK:\r\n" + stn.LastMicrocodeError.StackTrace);
                TestContext.Out.WriteLine($"  cpu P=0x{_cpu.Regs.P:X8} Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)} stopped={_cpu.State.Stopped}");
                // FAULT-TIME EA registers (2026-08-19): pin the exact address the OOB read at Mpc 0o646
                // (CALL_1 READ ADACT) used, so we can guard/route it. LatchedEa is what the READ case reads;
                // OcaEa/Op1Ea are the operand EAs; Dpa is the CALL target (0xF80000FF for the MON), SC12
                // (Wrf[21]) the resolved callee entry. This decides the seg-31-guard follow-up.
                TestContext.Out.WriteLine(
                    $"  FAULT-TIME EA regs: LatchedEa=0x{_cpu.Regs.LatchedEa:X8} OcaEa=0x{_cpu.Regs.OcaEa:X8} " +
                    $"Op1Ea=0x{_cpu.Regs.Op1Ea:X8} Dpa=0x{_cpu.Regs.Dpa:X8} SC12(Wrf21)=0x{_cpu.Regs.Wrf[21]:X8} " +
                    $"OcaKind={_cpu.Regs.OcaKind} OcaEa>>27={_cpu.Regs.OcaEa >> 27} LatchedEa>>27={_cpu.Regs.LatchedEa >> 27}");
                // Is program-MMS enabled at the fault? If OFF, the seg-1 EA (0x08...) is read as RAW physical
                // (~128MB) -> OOB, and the fix is "keep/auto-enable program-MMS through the MON CALL". If ON,
                // the seg-1 page (0x47) translation resolved OOB (bad PTE) -> the fix is in the MMS leaf walk.
                TestContext.Out.WriteLine($"  FAULT MMS STATE: ProgramMmsEnabled={_cpu.ProgramMmsEnabled}");
                // Peek the guest instruction bytes the fetch would read at P - shows whether the swapper
                // code is actually present there or the fetch hit an unmapped/zero page (code not yet
                // demand-paged in). Guarded: an out-of-range/faulting read must not fail the probe.
                try
                {
                    uint pAddr = _cpu.Regs.P;
                    var sb2 = new StringBuilder($"  guest mem @P=0x{pAddr:X8}: ");
                    for (int i = 0; i < 12; i++)
                        sb2.Append(((byte)(_cpu.Memory.Read(pAddr + (uint)i, 1) & 0xFF)).ToString("X2")).Append(' ');
                    TestContext.Out.WriteLine(sb2.ToString().TrimEnd());
                }
                catch (Exception mex)
                {
                    TestContext.Out.WriteLine($"  guest mem @P read threw: {mex.GetType().Name}: {mex.Message}");
                }

                // ===================================================================================
                // CODE-13 DESCRIPTOR-TABLE PROBE [2026-08-20]. Carve (swapper-k01-pseg.asm:4396-4565 +
                // resolver 0o30232 @pseg:4072): the swapper's page-frame RESOLVE worker 0o32100
                // (0x08003440) reads a descriptor at seg-1 virtual `r2 = 0x08038000 + b.24*0o144`
                // (0o144 = 100 bytes/entry), calls resolver 0o30232 which reads the WORD at desc+0o32
                // (the page-frame LINK). If that word is ZERO -> resolver returns 0 -> retry; after 3
                // zeros (b.50 > 2) the worker loads reason 13 and MON-377Bs the fatal reporter at
                // 0x08000677 = the "Fatal error from Swapper" we see. So code-13 == desc+0o32 read as 0
                // three times. This probe decides the root cause between exactly two candidates:
                //   (a) the descriptor table is genuinely UNPOPULATED (DOM/swapper load or nd-500-mon
                //       never seeded it) -> every link word is 0 AND our translate agrees with a raw
                //       DATA-cap walk;  vs
                //   (b) our seg-1 DATA translation of 0x08038000+ lands on the WRONG physical page ->
                //       TryTranslateProcessData disagrees with the independent DATA-cap table walk, so
                //       the worker reads zeros from an unpopulated page while real descriptors sit
                //       elsewhere (the seg-1 "untested twin" of the DIT/PIA fix).
                // No CPU change: TryTranslateProcessData IS the data-MMS path the worker's read uses.
                // ===================================================================================
                TestContext.Out.WriteLine("----- CODE-13 DESCRIPTOR-TABLE PROBE (seg-1 0x08038000, stride 0o144) -----");
                {
                    const uint DescBase = 0x08038000u;   // seg-1 virtual base of the descriptor array
                    const uint Stride = 0x64u;           // 0o144 = 100 bytes/entry (carved)
                    const uint LinkOff = 0x1Au;          // desc+0o32 (=26 dec) = page-frame link WORD (resolver 0o30232 tests this)
                    const uint FlagOff = 0x5u;            // desc+5 = validity byte (tested `and $20`/`and $40`)

                    // (0) Current frame locals - if we stopped inside/near the worker, B-relative b.24/
                    // b.50 name the exact descriptor index + retry count. B may be the fatal REPORTER's
                    // frame by now (it ENTS too); printed for reference, read through the data-MMS.
                    uint bReg = _cpu.Regs.B;
                    string FrameLocal(uint off)
                    {
                        uint va = bReg + off;
                        if (bReg != 0 && _cpu.TryTranslateProcessData(va, false, out uint ph))
                            return TryMicroRead(ph, 4, out uint fv) ? $"0x{fv:X8}" : "(oob)";
                        return "(xlate-fail)";
                    }
                    // Octal frame offsets -> hex: b.24=0x14, b.44=0x24, b.50=0x28, b.60=0x30.
                    TestContext.Out.WriteLine($"  frame B=0x{bReg:X8}  b.24(idx)={FrameLocal(0x14u)} "
                        + $"b.44(descptr)={FrameLocal(0x24u)} b.50(retry)={FrameLocal(0x28u)} b.60(reason)={FrameLocal(0x30u)}");

                    // (1) The WORKER'S-EYE translation of the descriptor base (what 0o32100 actually reads).
                    bool wOk = _cpu.TryTranslateProcessData(DescBase, false, out uint wPhys);
                    TestContext.Out.WriteLine($"  TryTranslateProcessData(0x{DescBase:X8}) => {(wOk ? $"phys=0x{wPhys:X8} (ram 0x{0x420000u + wPhys:X8})" : "FAIL/unmapped")}  ProgramMmsEnabled={_cpu.ProgramMmsEnabled}");

                    // (2) INDEPENDENT ground-truth DATA-cap walk for seg-1 0x08038000 (mirrors the CALLG
                    // program-cap walk above, but through the DATA capability at DIT+0x40+seg*2). If this
                    // resolves to a DIFFERENT page than (1), the worker is reading the wrong page = case (b).
                    {
                        uint pstp = _cpu.Regs.Imm[0];
                        uint ps = _cpu.Regs.Imm[5];
                        uint pstView = pstp << 11;
                        uint procPste = ReadWord(0x420000u + pstView + ps * 4u);
                        uint procPfn = procPste & 0x3FFFFFFFu;
                        uint procMode = procPste >> 30;
                        uint ditView = procMode == 0 ? (procPfn << 11)
                            : procMode == 1 ? ((ReadWord(0x420000u + (procPfn << 11)) & 0x3FFFFFFFu) << 11)
                            : 0u;
                        uint seg = (DescBase >> 27) & 0x1F;         // = 1
                        uint l2 = (DescBase >> 11) & 0x1FF;         // = 0x70 (seg-1 page 0x70)
                        uint off = DescBase & 0x7FFu;               // = 0
                        ushort dataCap = ReadHalf(0x420000u + ditView + 0x40u + seg * 2u);
                        uint psn = (uint)(dataCap & 0x1FFF);
                        uint pste = ReadWord(0x420000u + pstView + psn * 4u);
                        uint mode = pste >> 30; uint pfn = pste & 0x3FFFFFFFu;
                        uint rawPhysView = 0xFFFFFFFFu;
                        if (mode == 1) { uint pte = ReadWord(0x420000u + (pfn << 11) + l2 * 4u); rawPhysView = ((pte & 0x3FFFFFFFu) << 11) | off; }
                        else if (mode == 2) { uint l1 = ReadWord(0x420000u + (pfn << 11) + 0u); uint l1p = l1 & 0x3FFFFFFFu; uint pte = ReadWord(0x420000u + (l1p << 11) + l2 * 4u); rawPhysView = ((pte & 0x3FFFFFFFu) << 11) | off; }
                        else if (mode == 0) { rawPhysView = (pfn << 11) | off; }
                        TestContext.Out.WriteLine($"  RAW DATA-cap walk: ditView=0x{ditView:X} dataCap[seg{seg}]=0x{dataCap:X4} PSN={psn} PSTE=0x{pste:X8} mode={mode} l2=0x{l2:X} => rawPhysView=0x{rawPhysView:X8}");
                        if (wOk && rawPhysView != 0xFFFFFFFFu)
                            TestContext.Out.WriteLine($"  TRANSLATE MATCH: worker=0x{wPhys:X8} raw=0x{rawPhysView:X8} => {(wPhys == rawPhysView ? "SAME PAGE (agree)" : "DIFFERENT PAGE => seg-1 TRANSLATION BUG (case b)")}");
                        if (rawPhysView != 0xFFFFFFFFu && (0x420000u + (rawPhysView & ~0xFu)) + 32u < 0xC20000u)
                            DumpMpm(0x420000u + (rawPhysView & ~0xFu), 32, $"raw-walk descriptor page @physView0x{rawPhysView:X}");
                    }

                    // (3) SCAN the descriptor array as the worker sees it: for each index i, translate
                    // desc+0o32 (link word) and desc+5 (flag byte) and read them. Summarise how many are
                    // non-zero, list the first few non-zero, and flag whether ALL are zero (case a).
                    // `oob` is counted SEPARATELY from `xlateFail` on purpose: a translate failure
                    // means the page table said "not mapped", whereas out-of-bounds means it said
                    // "mapped" and pointed at a physical page that does not exist. The second is a
                    // page-table defect and is the more interesting of the two. See TryMicroRead.
                    int scanned = 0, xlateFail = 0, oob = 0, linkNonZero = 0, flagValid = 0;
                    var firstNZ = new System.Collections.Generic.List<string>();
                    var firstOob = new System.Collections.Generic.List<string>();
                    for (uint i = 0; i < 0x80; i++)
                    {
                        uint va = DescBase + i * Stride;
                        scanned++;
                        bool okL = _cpu.TryTranslateProcessData(va + LinkOff, false, out uint pL);
                        bool okF = _cpu.TryTranslateProcessData(va + FlagOff, false, out uint pF);
                        if (!okL || !okF) { xlateFail++; continue; }
                        if (!TryMicroRead(pL, 4, out uint link) | !TryMicroRead(pF, 1, out uint flag))
                        {
                            oob++;
                            if (firstOob.Count < 12)
                                firstOob.Add($"    OOB i={i} va=0x{va:X8} link phys=0x{pL:X8} flag phys=0x{pF:X8}");
                            continue;
                        }
                        if (link != 0) linkNonZero++;
                        if ((flag & 0x60) != 0) flagValid++;   // $20 | $40 validity bits
                        if (link != 0 && firstNZ.Count < 12)
                            firstNZ.Add($"    i={i} va=0x{va:X8} link[+0o32]=0x{link:X8} flag[+5]=0x{flag:X2}");
                    }
                    TestContext.Out.WriteLine($"  SCAN {scanned} descriptors: linkNonZero={linkNonZero} flagValid={flagValid} xlateFail={xlateFail} oob={oob}");
                    for (int i = 0; i < firstOob.Count; i++) TestContext.Out.WriteLine(firstOob[i]);
                    if (oob != 0)
                        TestContext.Out.WriteLine($"  ==> {oob} descriptor(s) TRANSLATED to a physical page with NO backing store. "
                            + "That is a page-table defect in its own right (the walk said 'mapped' and pointed nowhere), NOT case (a).");
                    // GUARD [2026-08-24]: only a descriptor we actually READ can testify that it is
                    // zero. On the first run with the oob counting in place, 128 of 128 descriptors
                    // came back oob and ZERO were read - yet this line still printed "ALL link words
                    // ZERO", which reads as positive evidence for case (a). It is not evidence of
                    // anything: linkNonZero was 0 because nothing was ever loaded into it. A count
                    // that stayed at its initial value because the loop never ran is the ND500
                    // false negative - it looks identical to a real measurement in the log.
                    int actuallyRead = scanned - xlateFail - oob;
                    if (actuallyRead == 0)
                        TestContext.Out.WriteLine($"  ==> NO CONCLUSION POSSIBLE: 0 of {scanned} descriptors were readable "
                            + $"(xlateFail={xlateFail} oob={oob}). This says NOTHING about case (a) vs (b) - fix the "
                            + "translation/backing problem first, then re-run.");
                    else if (linkNonZero == 0)
                        TestContext.Out.WriteLine($"  ==> ALL {actuallyRead} READ link words ZERO: the descriptor table is UNPOPULATED as the worker sees it (case a: load/config never seeded it, OR case b if the RAW walk above disagrees).");
                    for (int i = 0; i < firstNZ.Count; i++) TestContext.Out.WriteLine(firstNZ[i]);

                    // (4) POOL HEAD + SLOT COUNT [2026-08-20]. Carve agent: the swapper's physical-page
                    // POOL is read by allocator 0o30616 at seg-1 [0x080249D0]; empty pool → allocator
                    // fatal (code 3). And the valid Table-A slot range is [7 .. [0x080128E4]], where
                    // [0x080128E4] is the SLOT COUNT (staged small/zero in prior runs → everything
                    // rejects). These two words decide the code-13 root cause between:
                    //   - pool/slot-count ZERO  → pages never reached the swapper (transport / bring-up),
                    //   - pool/slot-count NON-ZERO but resolve still fails → swapper-logic/state defect
                    //     (bad index, corrupted descriptor, or the per-process-state angle).
                    void ReadSeg1Word(uint va, string name)
                    {
                        if (_cpu.TryTranslateProcessData(va, false, out uint ph))
                        {
                            // Bounds-safe: a mapped-but-unbacked page must print as (oob), not throw.
                            string shown = TryMicroRead(ph, 4, out uint val) ? $"0x{val:X8}" : "(oob - mapped to a page with no backing store)";
                            TestContext.Out.WriteLine($"  {name}: [0x{va:X8}] => phys=0x{ph:X8} value={shown}");
                            // dump 8 words around it so a free-list / count structure is visible
                            for (uint w = 0; w < 4; w++)
                                if (_cpu.TryTranslateProcessData(va + w * 4u, false, out uint pw))
                                    TestContext.Out.WriteLine($"      +{w * 4}: "
                                        + (TryMicroRead(pw, 4, out uint wv) ? $"0x{wv:X8}" : "(oob)"));
                        }
                        else TestContext.Out.WriteLine($"  {name}: [0x{va:X8}] => xlate FAIL/unmapped");
                    }
                    TestContext.Out.WriteLine("  ---- swapper page-pool state ----");
                    ReadSeg1Word(0x080128E4u, "Table-A SLOT COUNT [0x080128E4]");
                    ReadSeg1Word(0x080249D0u, "page-POOL head [0x080249D0]");
                }

                // MMS ROOTS (2026-08-17): the microcode's D,IMM/DMM writes are captured into
                // regs.Imm[]/regs.Dmm[] (OperandRouter 600-618). Sub-index: PSTP=0 PUWP=1 LA=2 WR=3
                // CAP=4 PS=5 PHS=6 DOM=7 MEM=8. CNTXTLOAD loads the swapper's PST/PCB/domain roots
                // through here. Dump them (+ Dpa, the CED_TO_DIT PCB pointer) so we can pin the
                // latch->byte-base mapping and feed MmsUnit.Translate. IMM = instruction-fetch side
                // (the P=0x08000004 fetch that faulted); DMM = data side.
                var rg = _cpu.Regs;
                TestContext.Out.WriteLine("----- MMS ROOTS (regs.Imm / regs.Dmm latches) -----");
                TestContext.Out.WriteLine(
                    $"  IMM: PSTP=0x{rg.Imm[0]:X8} PUWP=0x{rg.Imm[1]:X8} CAP=0x{rg.Imm[4]:X8} "
                    + $"PS=0x{rg.Imm[5]:X8} DOM=0x{rg.Imm[7]:X8}");
                TestContext.Out.WriteLine(
                    $"  DMM: PSTP=0x{rg.Dmm[0]:X8} PUWP=0x{rg.Dmm[1]:X8} CAP=0x{rg.Dmm[4]:X8} "
                    + $"PS=0x{rg.Dmm[5]:X8} DOM=0x{rg.Dmm[7]:X8}");
                TestContext.Out.WriteLine($"  Dpa(CED_TO_DIT)=0x{rg.Dpa:X8}");
                var sbI = new StringBuilder("  IMM[0..15]:");
                var sbD = new StringBuilder("  DMM[0..15]:");
                for (int i = 0; i < 16; i++) { sbI.Append($" {rg.Imm[i]:X8}"); sbD.Append($" {rg.Dmm[i]:X8}"); }
                TestContext.Out.WriteLine(sbI.ToString());
                TestContext.Out.WriteLine(sbD.ToString());

                // CANDIDATE PST/PCB BASES (2026-08-17): captured roots PSTP=0x74 PUWP=0x53 DOM=0,
                // Dpa=0x80 => pcb_base=0 (kernel domain 0). Roots are small => PFN, base = PFN<<11 (2KB
                // pages). Dump guest mem at each candidate so we can CONFIRM which holds a real PST
                // (4-byte PSTEs) / PCB (capability halfwords) before wiring MmsUnit. Port-B view V ->
                // DeviceRAM 0x420000+V. For domain-0/segment-1 program fetch the capability sits at
                // pcb_base + 0 (prog cap) + segment(1)*2 = view 2; the PSTE at PstBase + PSN*4.
                uint pstpPfn = rg.Imm[0], puwpPfn = rg.Imm[1];
                DumpMpm(0x420000u, 32, "cand PCB @ Port-B view 0 (pcb_base=0)");
                DumpMpm(0x420000u + 0x80u, 16, "cand DIT @ Dpa=0x80");
                if (pstpPfn != 0) DumpMpm(0x420000u + (pstpPfn << 11), 32, $"cand PST @ PSTP<<11 (view 0x{(pstpPfn << 11):X})");
                if (puwpPfn != 0) DumpMpm(0x420000u + (puwpPfn << 11), 16, $"cand @ PUWP<<11 (view 0x{(puwpPfn << 11):X})");
                DumpMpm(0x420000u + pstpPfn, 8, $"cand PSTP as raw byte view 0x{pstpPfn:X}");

                // FULL MMS WALK TRACE for the swapper program fetch P=0x08000004 (segment 1, offset 4).
                // Mirrors MmsUnit.Translate step-by-step against the LIVE guest tables so the log shows
                // the leaf PTE and the resolved code page directly - the open question after the fetch
                // stopped translating instead of crashing: is the resolved page zero (code not yet
                // demand-paged) or did a base/offset land us on the wrong page? [MMS fetch walk 2026-08-17]
                {
                    const uint fetchVa = 0x08000004u;
                    uint segment = (fetchVa >> 27) & 0x1F;
                    uint offset = fetchVa & 0x7FFu;
                    uint pstBaseView = pstpPfn << 11;            // pcb_base = 0 (Dpa=0x80, DOM=0)
                    uint capView = 0u + 0u + segment * 2u;       // pcb_pc[segment] (prog cap offset 0)
                    ushort cap = ReadHalf(0x420000u + capView);
                    uint psn = (uint)(cap & 0x1FFF);
                    uint psteView = pstBaseView + psn * 4u;
                    uint pste = ReadWord(0x420000u + psteView);
                    uint mode = pste >> 30, ppfn = pste & 0x3FFFFFFFu;
                    TestContext.Out.WriteLine($"----- MMS WALK P=0x{fetchVa:X8}: seg={segment} off=0x{offset:X} cap@view0x{capView:X}=0x{cap:X4} PSN={psn} PSTE@view0x{psteView:X}=0x{pste:X8} mode={mode} pfn=0x{ppfn:X}");
                    if (mode == 1) // ASI single-level: leaf PTE indexed by L2 (=0 here)
                    {
                        uint pteView = (ppfn << 11) + 0u;
                        uint pte = ReadWord(0x420000u + pteView);
                        uint leafPfn = pte & 0x3FFFFFFFu;
                        bool ro = (pte >> 31) != 0;
                        uint physView = (leafPfn << 11) | offset;
                        TestContext.Out.WriteLine($"       ASI leaf PTE@view0x{pteView:X}=0x{pte:X8} leafPfn=0x{leafPfn:X} ro={ro} => physView=0x{physView:X}");
                        DumpMpm(0x420000u + (physView & ~0xFu), 16, $"resolved code page @physView0x{physView:X}");
                    }
                    else if (mode == 2) // ADI two-level
                    {
                        uint l1View = (ppfn << 11) + 0u;
                        uint l1 = ReadWord(0x420000u + l1View);
                        uint l1Pfn = l1 & 0x3FFFFFFFu;
                        uint l2View = (l1Pfn << 11) + 0u;
                        uint pte = ReadWord(0x420000u + l2View);
                        uint leafPfn = pte & 0x3FFFFFFFu;
                        uint physView = (leafPfn << 11) | offset;
                        TestContext.Out.WriteLine($"       ADI L1@0x{l1View:X}=0x{l1:X8} l1pfn=0x{l1Pfn:X} L2@0x{l2View:X}=0x{pte:X8} leafPfn=0x{leafPfn:X} => physView=0x{physView:X}");
                        DumpMpm(0x420000u + (physView & ~0xFu), 16, $"resolved code page @physView0x{physView:X}");
                    }
                    else if (mode == 0) // AZI direct single page
                    {
                        uint physView = (ppfn << 11) | offset;
                        TestContext.Out.WriteLine($"       AZI direct => physView=0x{physView:X}");
                        DumpMpm(0x420000u + (physView & ~0xFu), 16, $"resolved code page @physView0x{physView:X}");
                    }
                }

                // PER-SEGMENT WALK + CODE-PRESENCE [2026-08-18]. Decisive test of the new hypothesis:
                // the swapper's segment-1 program capability maps to the LOW system-table pages
                // (0x53=WIP/PGU, 0x54=regblock, 0x74=PST) while the real macrocode landed at 0xE9..0xFB.
                // So maybe the swapper CODE is in a DIFFERENT segment than the entry PC (seg 1) points at.
                // For each segment 0..4 resolve its program capability -> leaf page-0 PFN, then report how
                // many non-zero bytes that resolved physical page holds. The segment whose page-0 lands on
                // a DENSE (~2000 non-zero) page IS where the code is; if that's not segment 1, the entry PC
                // / context-block P is the bug, not the page tables.
                {
                    uint pstBaseView = pstpPfn << 11;
                    // Local resolver: capability halfword -> resolved page-0 physical PFN + non-zero count.
                    // Returns a formatted string. [2026-08-18 program-vs-data cap mix-up hunt]
                    string ResolveCap(ushort capHalf)
                    {
                        uint psn = (uint)(capHalf & 0x1FFF);
                        uint pste = ReadWord(0x420000u + pstBaseView + psn * 4u);
                        uint m = pste >> 30, ppfn = pste & 0x3FFFFFFFu;
                        uint leaf;
                        if (m == 1) leaf = ReadWord(0x420000u + (ppfn << 11)) & 0x3FFFFFFFu;
                        else if (m == 2)
                        {
                            uint l1 = ReadWord(0x420000u + (ppfn << 11)) & 0x3FFFFFFFu;
                            leaf = ReadWord(0x420000u + (l1 << 11)) & 0x3FFFFFFFu;
                        }
                        else leaf = ppfn;
                        uint pr = 0x420000u + (leaf << 11);
                        int nz = 0; for (uint o = 0; o < 0x800u; o++) if (_octobus.DeviceRAM.Read(pr + o) != 0) nz++;
                        return $"PSN={psn} mode={m} pstePfn=0x{ppfn:X} => page0=0x{leaf:X} ram=0x{pr:X8} nz={nz}{(nz > 1000 ? " <==DENSE(code)" : "")}";
                    }
                    for (uint seg = 0; seg <= 4; seg++)
                    {
                        // Program capability = pcb + seg*2 ; Data capability = pcb + 64(0x40) + seg*2.
                        // This tests the hypothesis that the instruction fetch is reading the DATA cap:
                        // if the DATA-cap of seg 1 resolves to the DENSE code page, program/data cap offsets
                        // are swapped vs the real ND-5000 PCB. [2026-08-18]
                        ushort progCap = ReadHalf(0x420000u + seg * 2u);
                        ushort dataCap = ReadHalf(0x420000u + 0x40u + seg * 2u);
                        TestContext.Out.WriteLine($"----- SEG {seg} (P=0x{(seg << 27) | 4u:X8}) PROG cap@0x{seg * 2u:X}=0x{progCap:X4}: {ResolveCap(progCap)}");
                        TestContext.Out.WriteLine($"                         DATA cap@0x{0x40u + seg * 2u:X}=0x{dataCap:X4}: {ResolveCap(dataCap)}");
                    }
                    // Raw PCB capability region [0..0x80) as halfwords, so both cap tables are visible + we
                    // can spot which slot holds PSN 2 (the code) and PSN 1 (the data). [2026-08-18]
                    DumpMpm(0x420000u, 64, "PCB capability region pcb[0..0x80) (prog caps 0x00.., data caps 0x40..)");
                }

                // ★ CORRECT-BASE DIT + DATA-TRANSLATION REPLAY [2026-08-20]: the SEG loop above reads
                // capabilities from FLAT base 0 (0x420000+seg*2), but after the 2026-08-19 PIA fix the LIVE
                // MMS resolves the capability/DIT base by walking the PROCESS SEGMENT (MM,PS) through the PST
                // (procSegView), NOT flat 0. So the real DATA capability for the faulting seg-1 read lives at
                // procSegView. This block reproduces MmsUnit.Translate(isInstruction=false) for the two fault
                // effective addresses (LatchedEa/Op1Ea=0x08023D6C and OcaEa=0x08023E9C) at the CORRECT base,
                // with every guest read bounds-guarded, to show exactly which read goes out of bounds and why.
                // Answers the open question: is 0x08023D6C a legit mapped data EA (bug in our operand EA /
                // translation) or genuinely unmapped (a real page fault the emulator must RAISE, not throw)?
                {
                    uint psForDit = _cpu.Regs.Imm[5];                 // MM,PS process-segment number (observed 3)
                    uint pstBaseView = pstpPfn << 11;                 // MM,PSTP<<11 (observed 0x3A000)
                    uint procPste = ReadWord(0x420000u + pstBaseView + psForDit * 4u);
                    uint procMode = procPste >> 30, procPfn = procPste & 0x3FFFFFFFu;
                    // Resolve the process-segment page-0 base exactly like MmsUnit.ResolvePhysicalSegmentBase.
                    uint procSegView;
                    if (procMode == 0) procSegView = procPfn << 11;
                    else if (procMode == 1) procSegView = (ReadWord(0x420000u + (procPfn << 11)) & 0x3FFFFFFFu) << 11;
                    else { uint l1b = ReadWord(0x420000u + (procPfn << 11)) & 0x3FFFFFFFu; procSegView = (ReadWord(0x420000u + (l1b << 11)) & 0x3FFFFFFFu) << 11; }
                    TestContext.Out.WriteLine($"----- CORRECT-BASE DIT: MM,PS={psForDit} PST[{psForDit}]=0x{procPste:X8} mode={procMode} => procSegView=0x{procSegView:X} (ram 0x{0x420000u + procSegView:X8})");
                    DumpMpm(0x420000u + procSegView, 32, "DIT PROG caps [0x00..0x40) @ CORRECT base");
                    DumpMpm(0x420000u + procSegView + 0x40u, 32, "DIT DATA caps [0x40..0x80) @ CORRECT base");

                    // Replay the DATA translation for the two fault EAs, bounds-guarded (this IS the fault chase).
                    uint[] faultVas = { 0x08023D6Cu, 0x08023E9Cu };
                    for (int vi = 0; vi < faultVas.Length; vi++)
                    {
                        uint va = faultVas[vi];
                        uint seg = (va >> 27) & 0x1F, l1 = (va >> 20) & 0x7F, l2 = (va >> 11) & 0x1FF, off = va & 0x7FFu;
                        TestContext.Out.WriteLine($"----- DATA XLATE va=0x{va:X8}: seg={seg} l1=0x{l1:X} l2=0x{l2:X} off=0x{off:X}");
                        uint capAddr = 0x420000u + procSegView + 0x40u + seg * 2u;  // pcb_dc[seg]
                        try
                        {
                            ushort cap = ReadHalf(capAddr);
                            uint psn = (uint)(cap & 0x1FFF);
                            bool wrp = (cap & 0x8000) != 0;
                            uint psteAddr = 0x420000u + pstBaseView + psn * 4u;
                            uint pste = ReadWord(psteAddr);
                            uint mode = pste >> 30, ppfn = pste & 0x3FFFFFFFu;
                            TestContext.Out.WriteLine($"       DATA cap@ram0x{capAddr:X8}=0x{cap:X4} (PSN={psn} wrp={wrp}) PSTE@ram0x{psteAddr:X8}=0x{pste:X8} mode={mode} pstePfn=0x{ppfn:X}");
                            if (mode == 1) // ASI single-level
                            {
                                ulong pteAddr = 0x420000ul + ((ulong)ppfn << 11) + l2 * 4u;
                                bool inWin = pteAddr < 0xC20000ul;
                                TestContext.Out.WriteLine($"       ASI leaf PTE addr=ram0x{pteAddr:X} (in-window={inWin})");
                                if (inWin)
                                {
                                    uint pte = ReadWord((uint)pteAddr);
                                    uint leaf = pte & 0x3FFFFFFFu;
                                    ulong physView = ((ulong)leaf << 11) | off;
                                    TestContext.Out.WriteLine($"       ASI leaf PTE=0x{pte:X8} leafPfn=0x{leaf:X} => physView=0x{physView:X} ram=0x{0x420000ul + physView:X} (in-window={(0x420000ul + physView < 0xC20000ul)})");
                                }
                            }
                            else if (mode == 0) // AZI direct
                            {
                                TestContext.Out.WriteLine($"       AZI direct: l2=0x{l2:X} (nonzero => would PAGE FAULT, not throw)");
                            }
                            else // ADI two-level
                            {
                                ulong l1Addr = 0x420000ul + ((ulong)ppfn << 11) + l1 * 4u;
                                bool inWin = l1Addr < 0xC20000ul;
                                TestContext.Out.WriteLine($"       ADI L1 addr=ram0x{l1Addr:X} (in-window={inWin})");
                                if (inWin)
                                {
                                    uint l1w = ReadWord((uint)l1Addr); uint l1pfn = l1w & 0x3FFFFFFFu;
                                    ulong pteAddr = 0x420000ul + ((ulong)l1pfn << 11) + l2 * 4u;
                                    bool inWin2 = pteAddr < 0xC20000ul;
                                    TestContext.Out.WriteLine($"       ADI L1=0x{l1w:X8} l1pfn=0x{l1pfn:X} L2 addr=ram0x{pteAddr:X} (in-window={inWin2})");
                                    if (inWin2)
                                    {
                                        uint pte = ReadWord((uint)pteAddr); uint leaf = pte & 0x3FFFFFFFu;
                                        ulong physView = ((ulong)leaf << 11) | off;
                                        TestContext.Out.WriteLine($"       ADI L2 PTE=0x{pte:X8} leaf=0x{leaf:X} => physView=0x{physView:X}");
                                    }
                                }
                            }
                        }
                        catch (System.Exception ex)
                        {
                            TestContext.Out.WriteLine($"       *** OOB/throw during DATA xlate replay: {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                }

                // Dump where the servicer actually wrote its answer (compare to 0x428D30). Guard to the
                // DeviceRAM window [0x420000, 0xC20000) so a word/other-base address does not fault.
                uint lpm = sv.LastProcessedMessageAddress;
                if (lpm >= 0x420000u && lpm < 0xC20000u)
                    DumpStopRecord(lpm, "servicer LastProcessedMessage");
                else if (lpm != 0)
                    TestContext.Out.WriteLine($"  (LastProcessedMessageAddress 0x{lpm:X8} is OUTSIDE the DeviceRAM window - not a Port-A byte address)");
            }

            mmem.WriteObserver = null;
            mmem.ReadObserver = null;
            lock (wgate)
            {
                TestContext.Out.WriteLine($"----- CPU reads of the mailbox region (LOCK_QUE semaphore): {firstReads.Count} captured -----");
                for (int i = 0; i < firstReads.Count; i++)
                    TestContext.Out.WriteLine("  " + firstReads[i]);
                TestContext.Out.WriteLine($"----- CPU-side MPM writes during the drive: {mpmWrites} total -----");
                for (int i = 0; i < firstWrites.Count; i++)
                    TestContext.Out.WriteLine("  CPU-WRITE " + firstWrites[i]);
                if (mpmWrites == 0)
                    TestContext.Out.WriteLine("  (the started microcode wrote NOTHING to MPM - still not reaching the answer path)");
                TestContext.Out.WriteLine("----- CPU write-address 64KB-page histogram (where PHYSWR swapper pages land) -----");
                foreach (var kv in writePages)
                    TestContext.Out.WriteLine($"  WPAGE view=0x{kv.Key:X8} ram=0x{(kv.Key + 0x420000u):X8} count={kv.Value}");
                // CODE-PAGE bucket detail (view 0x20000-0x2FFFF): 2KB-page histogram + the exact writes, so
                // we can see whether the swapper code was copied into the resolved page 0x29800 (=phys 0x53)
                // or landed on a different 2KB page/offset. [swapper code-load hunt 2026-08-17]
                TestContext.Out.WriteLine("----- CODE-PAGE bucket 0x20000-0x2FFFF: 2KB-page histogram (resolved swapper page = view 0x29800) -----");
                foreach (var kv in codeBucket2k)
                    TestContext.Out.WriteLine($"  W2K view=0x{kv.Key:X6} ram=0x{(kv.Key + 0x420000u):X8} count={kv.Value}");
                TestContext.Out.WriteLine($"----- CODE-PAGE bucket exact writes ({codeBucketWrites.Count}) -----");
                foreach (var s in codeBucketWrites) TestContext.Out.WriteLine("  " + s);
                // Full segment-1 leaf page table (PSTE[1] pfn 0xE6 -> view 0xE6<<11 = 0x73000): dump 64
                // halfwords = 32 PTEs to see if it is a real populated table or only entry[0]=0x53.
                DumpMpm(0x420000u + (0xE6u << 11), 64, "seg-1 leaf page table @view0x73000 (PSTE[1] pfn 0xE6)");

                // ZERO-OVERHEAD END-OF-BOOT 5MPM CONTENT SCAN (the decisive code-load evidence, no per-access
                // hook): scan the shared DeviceRAM window in 2KB-page (ND-500 physical page) granularity and
                // report every page that holds ANY non-zero content - i.e. WHERE SINTRAN's "Loading Swapper"
                // actually put bytes. The swapper's fetch maps to ND-500 page 0x53 (ram 0x449800); if the code
                // lives on some OTHER page, that is a 5MPM base/mapping mismatch. Then hexdump the first few
                // non-zero pages + page 0x53 itself. [swapper code-load hunt 2026-08-17]
                // DeviceRAM is addressed with the SAME 0x420000-based byte addresses DumpMpm uses (Port-B
                // view V -> ram 0x420000+V). Scan 2 MB (ND-500 physical pages 0..0x3FF) - the swapper's pages
                // 0x53..0x72 sit low, and a MISPLACED code block within 2 MB is still caught.
                var ramScan = _octobus.DeviceRAM;
                const uint SCAN_BASE = 0x420000u;
                const uint SCAN_LEN = 0x200000u;   // 2 MB
                TestContext.Out.WriteLine("----- 5MPM CONTENT SCAN: non-zero ND-500 physical pages (base 0x420000, 2MB) -----");
                int nonZeroPages = 0;
                var firstNonZero = new System.Collections.Generic.List<uint>();
                for (uint pageBase = SCAN_BASE; pageBase < SCAN_BASE + SCAN_LEN; pageBase += 0x800u)
                {
                    int nz = 0; uint firstOff = 0; bool haveFirst = false;
                    for (uint o = 0; o < 0x800u; o++)
                    {
                        if (ramScan.Read(pageBase + o) != 0) { nz++; if (!haveFirst) { firstOff = o; haveFirst = true; } }
                    }
                    if (nz != 0)
                    {
                        nonZeroPages++;
                        uint nd500page = (pageBase - SCAN_BASE) >> 11;   // byte offset / 2048 = ND-500 phys page
                        if (firstNonZero.Count < 40) firstNonZero.Add(pageBase);
                        TestContext.Out.WriteLine($"  NZPAGE nd500page=0x{nd500page:X} ram=0x{pageBase:X8} nonzeroBytes={nz} firstOff=0x{firstOff:X}");
                    }
                }
                TestContext.Out.WriteLine($"----- 5MPM CONTENT SCAN: {nonZeroPages} non-zero pages total -----");
                // Hexdump page 0x53 (the swapper fetch target) and the first few non-zero pages so we can see
                // whether any of them hold ND-500 macrocode (and thus where the swapper code REALLY landed).
                DumpMpm(SCAN_BASE + (0x53u << 11), 32, "SWAPPER FETCH TARGET page 0x53 (P=0x08000004 maps here)");
                for (int i = 0; i < firstNonZero.Count && i < 12; i++)
                    DumpMpm(firstNonZero[i], 32, $"non-zero page 0x{((firstNonZero[i] - SCAN_BASE) >> 11):X}");

                // ── DECISIVE: the ND-100 (Port-A) WRITES into the table+code region ──
                // Resolves the leaf-table(0x53)-vs-code(0xE9) 0x96-page skew: shows what ND-500-MON
                // actually wrote and WHERE. Grouped by target page. If the leaf-table page (0x493000,
                // = ND-500 page 0xE6) receives writes of value 0x53.., ND-500-MON BUILT the stale
                // table; if it received 0xE9.. or no write, the table came another way. If page 0x53
                // (ram 0x449800) gets NO code write but 0xE9 (0x494800) does, ND-500-MON placed the
                // code at 0xE9 (so the leaf table is the wrong side of the skew). [2026-08-18]
                var portA = _octobus.SnapshotPortAWrites();
                TestContext.Out.WriteLine($"----- PORT-A (ND-100) WRITES in 0x449000..0x49E000: {portA.Count} captured -----");
                // Per-2KB-page histogram of the captured writes.
                var paHist = new System.Collections.Generic.SortedDictionary<uint, int>();
                for (int i = 0; i < portA.Count; i++)
                {
                    uint pg = portA[i].Addr & 0xFFFFF800u;
                    paHist[pg] = (paHist.TryGetValue(pg, out int c) ? c : 0) + 1;
                }
                foreach (var kv in paHist)
                    TestContext.Out.WriteLine($"  PA-PAGE ram=0x{kv.Key:X8} nd500page=0x{((kv.Key - SCAN_BASE) >> 11):X} writes={kv.Value}");
                // Exact writes into the three decisive pages: leaf table (0x493000), PST (0x45A000),
                // and the fetch-target page 0x53 (0x449800). First 48 of each.
                DumpPortAWritesForPage(portA, 0x493000u, "seg-1 LEAF TABLE page 0xE6 (non-zero PFN fills - 0x53.. or 0xE9..?)");
                DumpPortAWritesForPage(portA, 0x493800u, "seg-2 LEAF TABLE page 0xE7 (non-zero PFN fills)");
                DumpPortAWritesForPage(portA, 0x494000u, "seg-3 LEAF TABLE page 0xE8 (non-zero PFN fills)");
                DumpPortAWritesForPage(portA, 0x494800u, "actual code page 0xE9 (first non-zero code words)");
            }
        }

        /// <summary>DIAGNOSTIC: print up to 48 of the captured Port-A writes whose address falls in the
        /// 2KB page starting at <paramref name="pageBase"/>, in issue order (addr := value).</summary>
        private static void DumpPortAWritesForPage(
            System.Collections.Generic.List<(uint Addr, ushort Val)> writes, uint pageBase, string label)
        {
            uint lo = pageBase & 0xFFFFF800u;
            uint hi = lo + 0x800u;
            TestContext.Out.WriteLine($"----- PORT-A writes into {label} @ ram 0x{lo:X8} -----");
            int shown = 0;
            for (int i = 0; i < writes.Count && shown < 48; i++)
            {
                if (writes[i].Addr >= lo && writes[i].Addr < hi)
                {
                    TestContext.Out.WriteLine($"  PA ram=0x{writes[i].Addr:X8} (+0x{writes[i].Addr - lo:X3}) := 0x{writes[i].Val:X4}");
                    shown++;
                }
            }
            if (shown == 0) TestContext.Out.WriteLine("  (no Port-A writes captured in this page)");
        }

        /// <summary>Format the zero-write page histogram compactly.</summary>
        private static System.Collections.Generic.IEnumerable<string> PagesToStrings(
            System.Collections.Generic.SortedDictionary<uint, int> pages)
        {
            foreach (var kv in pages)
                yield return $"0x{kv.Key:X8}x{kv.Value}";
        }

        /// <summary>Dump <paramref name="words"/> big-endian 16-bit words of the shared MPM (octobus
        /// DeviceRAM) starting at byte address <paramref name="start"/>. Reveals whether SINTRAN built
        /// a real mailbox structure at our configured base.</summary>
        private void DumpMpm(uint start, int words, string label)
        {
            var ram = _octobus.DeviceRAM;
            var sb = new StringBuilder($"----- {label} @ 0x{start:X8}: ");
            for (int i = 0; i < words; i++)
            {
                uint a = start + (uint)(i * 2);
                ushort w = (ushort)((ram.Read(a) << 8) | ram.Read(a + 1));
                sb.Append(w.ToString("X4")).Append(' ');
            }
            TestContext.Out.WriteLine(sb.ToString().TrimEnd());
        }

        /// <summary>Read a big-endian 32-bit ND-500 word (2 halfwords) from the shared MPM.</summary>
        private uint ReadWord(uint byteAddr)
        {
            var ram = _octobus.DeviceRAM;
            return (uint)((ram.Read(byteAddr) << 24) | (ram.Read(byteAddr + 1) << 16)
                | (ram.Read(byteAddr + 2) << 8) | ram.Read(byteAddr + 3));
        }

        /// <summary>Read a big-endian 16-bit halfword from the shared MPM.</summary>
        private ushort ReadHalf(uint byteAddr)
        {
            var ram = _octobus.DeviceRAM;
            return (ushort)((ram.Read(byteAddr) << 8) | ram.Read(byteAddr + 1));
        }

        /// <summary>Dump + DECODE a 5MPM message / stop-record. Field offsets are HALFWORDS (16-bit ND-100
        /// words), per the message layout carved in the bus-interface reference: N5STA@2, X5CPU@4, MICFU@6,
        /// STOPR@11B(=9), NUMPA@12B(=10), MCNO@13B(=11), TRAPN@16B(=14). STOPR tells whether the swapper
        /// stopped for a MON call (MOCALL=1, needs SINTRAN to service) or a trap (TRAPCODE=2, TRAPN names it,
        /// page fault = 46B), which is exactly the P=0x08000004 frontier question.</summary>
        private void DumpStopRecord(uint msg, string label)
        {
            DumpMpm(msg, 32, $"STOP-RECORD ({label}) @byte");
            ushort n5sta = ReadHalf(msg + 2u * 2u);
            ushort x5cpu = ReadHalf(msg + 4u * 2u);
            ushort micfu = ReadHalf(msg + 6u * 2u);
            ushort stopr = ReadHalf(msg + 9u * 2u);   // STOPR = 11B
            ushort numpa = ReadHalf(msg + 10u * 2u);  // NUMPA = 12B
            ushort mcno = ReadHalf(msg + 11u * 2u);   // MCNO  = 13B
            ushort trapn = ReadHalf(msg + 14u * 2u);  // TRAPN = 16B
            string stoprName = stopr == 1 ? "MOCALL" : stopr == 2 ? "TRAPCODE" : stopr == 3 ? "5FMOCALL" : "?";
            string n5staName = n5sta == 0 ? "free" : n5sta == 1 ? "MSGN500" : n5sta == 2 ? "WAITING"
                : n5sta == 3 ? "ANSWER" : n5sta == 4 ? "5ERANSWER" : "?";
            TestContext.Out.WriteLine(
                $"  DECODE {label}: N5STA=0x{n5sta:X4}({n5staName}) X5CPU=0x{x5cpu:X4} MICFU=0x{micfu:X4} "
                + $"STOPR=0x{stopr:X4}({stoprName}) NUMPA=0x{numpa:X4} MCNO=0x{mcno:X4}(0o{Convert.ToString(mcno, 8)}) "
                + $"TRAPN=0x{trapn:X4}(0o{Convert.ToString(trapn, 8)})");
        }

        // ─────────────────────────────────────────────────────────────
        // MILESTONE 1: boot survives with the microword CPU attached (parked).
        // ─────────────────────────────────────────────────────────────
        [Test]
        public void Boot_To_SintranRunning_WithMicrowordCpuAttached()
        {
            Build(startRunThread: false);
            bool running = RunUntil("SINTRAN III RUNNING", 20_000);
            TestContext.Out.WriteLine(MicroStateLine("at RUNNING"));
            Assert.That(running, Is.True,
                "expected 'SINTRAN III RUNNING' with the MICROWORD ND-5000 CPU attached (parked)");
        }

        // ─────────────────────────────────────────────────────────────
        // MILESTONE 2 (capture): parked CPU, drive @nd-500. Documents that a parked
        // microword CPU never ticks (Mpc frozen at IDLE, P=0) and SINTRAN reports the
        // ND-5000 timeout. Capture-only (the transcript + MicroStateLine ARE the result).
        // ─────────────────────────────────────────────────────────────
        [Test]
        public void Drive_Nd500_Parked_Capture()
        {
            Build(startRunThread: false);
            DriveNd500AndCapture();
            Assert.Pass("captured the PARKED microword CPU register progression");
        }

        // ─────────────────────────────────────────────────────────────
        // MILESTONE 3 (capture): run thread ON, drive @nd-500. THE test of whether the
        // microword CPU executes forward once it is actually ticking - does @nd-500's
        // ACCP CS-load + STARTMIC + activation drive P off IDLE, or does it fault (comm
        // block unconfigured) / stay idle? A run-thread fault lands in the AppDomain
        // breadcrumb; the console transcript up to that point is still captured.
        // ─────────────────────────────────────────────────────────────
        [Test]
        public void Drive_Nd500_RunThread_Capture()
        {
            Build(startRunThread: true);
            DriveNd500AndCapture();
            Assert.Pass("captured the RUN-THREAD microword CPU register progression");
        }

        // ─────────────────────────────────────────────────────────────
        // TPE / SEMICS ORACLE (2026-08-22). Boot the COMBINED pack that carries BOTH the ND-500
        // monitor (+CONTROL-STORE microcode) AND the 211124 "ND-5000 Test Microprograms" (SEMICS
        // suite, user ND5000-SEMICS) - set ND5000_BOOT_IMAGE=F:\RC\RonnyTest\HDLC1\BIGDISK0-L-SEMICS.IMG.
        // Then drive the real TPE-MON test executive on the ND-100: start it, LOAD SEMICS,
        // INVESTIGATE-AND-RESERVE, RUN a microtest (default IDA-VERIFY-B00). The microtest is ND-100
        // code that downloads its diagnostic MICROCODE to the microword ND-5000 over the ACCP and
        // self-checks - so this runs a REAL ND hardware diagnostic through the full emulated
        // ND-100 + octobus/ACCP + microword ND-5000 stack, and BYPASSES the swapper (TPE drives the
        // 5000 directly). DISCOVERY run: the exact TPE/SEMICS prompts are unknown up front, so this
        // captures the whole console transcript with lenient markers and asserts nothing about the
        // outcome yet - the transcript tells us how far it gets and what to refine.
        // Test name via ND5000_SEMICS_TEST (default IDA-VERIFY-B00). Live transcript: LiveLogPath.
        // ─────────────────────────────────────────────────────────────
        [Test]
        [Explicit("TPE oracle: boot BIGDISK0-L-SEMICS (ND5000_BOOT_IMAGE) + RUN a SEMICS microtest via TPE-MON")]
        public void Drive_Tpe_Semics_Microtest()
        {
            Build(startRunThread: true);
            string test = Environment.GetEnvironmentVariable("ND5000_SEMICS_TEST") ?? "IDA-VERIFY-B00";

            // #56 TIMING FIX test: with the sniff require-init fix, the sniff latches SINTRAN's REAL
            // mailbox (0xB90610) during boot; enable the C# servicer FROM BOOT so it answers the first
            // 3RMICV watchdog at that base before SINTRAN's alive-wait times out. [#56 2026-08-23]
            if (Environment.GetEnvironmentVariable("ND5000_SNIFF_REQUIRE_INIT") == "1")
                _att.Station.ServiceMailboxOnClock = true;

            // NOTE 2026-08-23: an earlier revision forced the base + enabled ServiceMailboxOnClock HERE,
            // BEFORE the boot RunUntil. That STALLED the boot: with the servicer on, EVERY ND-100 clock
            // also walks the mailbox at the forced cell for the whole (~55s) boot, before SINTRAN has even
            // built the mailbox - the boot never reached RUNNING (testhost frozen 30+ min). The base is
            // known to matter only from SEMICS-reserve time, and the boot reaches RUNNING fine on its own,
            // so the force now lives AFTER login (below), not from boot. [#56 2026-08-23]

            try { if (File.Exists(LiveLogPath)) File.Delete(LiveLogPath); } catch { }
            LiveLog("===== TPE/SEMICS ORACLE DRIVE =====");
            Assert.That(RunUntil("SINTRAN III RUNNING", 20_000), Is.True, "boot reached RUNNING");
            LiveLog(MicroStateLine("at RUNNING"));
            _machine.TryEnableDeterministicIdleSkip();

            // ---- log in as SYSTEM (same pattern as DriveNd500AndCapture) ----
            RunFor(200);
            _machine.SerialDataOutput(ESC);
            RunUntilAny(ConsoleLength(), 3_000, "ENTER");
            int a = ConsoleLength(); Type("system"); RunUntilAny(a, 3_000, "PASSWORD");
            int b = ConsoleLength(); Type(""); RunUntilAny(b, 5_000, "@");
            LiveLog("after login: " + Tail(200));
            // #56 trace: clear the X5ACT activation-candidate capture so the reserve/watchdog writes
            // that follow are captured fresh. ReserveTrace() below decides base-match vs walk-bug.
            _att.Station.ClearActivationCandidates();

            // #56 FIX-A VALIDATION (env ND5000_FORCE_STARTMESS=<hex window offset>, e.g. 0x770000):
            // force the mailbox base to SINTRAN's REAL allocation (header = MpmStart + START_MESS =
            // 0x420000+0x770000 = 0xB90000, the 5FPMAILBOX_page*2048 the carve gave) and enable the
            // verified C# servicer keep-alive so it ANSWERS the 3RMICV watchdog at that base -> 5ALIVE
            // holds -> reserve should pass. This tests Fix A's core hypothesis WITHOUT the delicate
            // N500DF-derivation/microcode-INIT wiring. Default-off = zero risk. [#56 2026-08-22]
            string forceSm = Environment.GetEnvironmentVariable("ND5000_FORCE_STARTMESS");
            if (!string.IsNullOrEmpty(forceSm))
            {
                uint sm = Convert.ToUInt32(forceSm.Replace("0x", "").Replace("0X", ""), 16);
                uint header = MpmStart + sm;
                // LOCKED force: ForceMailboxBaseLocked (not plain ConfigureMailbox) so the @nd-500 bringup's
                // LOAD-CONTROL-STORE -> ENKICK -> ConfigureMailboxFromControlStore recompute (which uses the
                // START_MESS+cpu*256 formula and does NOT reproduce the real ext offset on the K pack) cannot
                // clobber the known-correct base we hold here. cpu 0. env sm = ext-base window offset
                // (0x770610 -> ext 0xB90610). [#56 2026-08-23]
                _att.Station.ForceMailboxBaseLocked(header, 0);
                // MEASURED 2026-08-23: ServiceMailboxOnClock=true walks the mailbox on EVERY ND-100
                // clock (servicePolls hit 600,000,000) and throttles the whole drive so hard that the
                // run reached only `pre-load-cs` in 25 min, where the un-forced run got all the way to
                // `EXIT nd-500`. On the MICROWORD path we want the MICROWORD to walk its own mailbox -
                // the C# servicer is the FUNCTIONAL-path crutch and running both is both wrong and
                // ruinously slow. So the servicer is now OPT-IN, separate from the base force:
                // ND5000_FORCE_SERVICER=1 turns it back on (needed if nothing else answers the 3RMICV
                // watchdog before CS-load). Default = base forced, servicer OFF. [#56 2026-08-23]
                bool useServicer = Environment.GetEnvironmentVariable("ND5000_FORCE_SERVICER") == "1";
                _att.Station.ServiceMailboxOnClock = useServicer;
                LiveLog($"[#56 force LOCKED] START_MESS=0x{sm:X} header=0x{header:X8} ext=0x{_att.Station.ExtBlockBase:X8} "
                    + $"ServiceMailboxOnClock={(useServicer ? "on" : "OFF (microword walks its own mailbox)")}");
            }

            // #56 EXPERIMENT: bring the ND-5000 up via the ND-500 monitor BEFORE starting TPE-MON, so
            // the octobus init/CS-load configures the mailbox base against SINTRAN's. The TPE-only path
            // skipped this, leaving the microcode comm block mis-based (ExtBlockBase 0x7FFFF6 vs
            // SINTRAN's ~0xB90xxx) so the 3RMICV watchdog was never answered -> reserve failed. No
            // START-SWAPPER (avoids the swapper livelock); SEMICS reserves the process directly.
            // Skippable via ND5000_TPE_SKIP_BRINGUP=1 to A/B the effect. [#56 2026-08-22]
            if (Environment.GetEnvironmentVariable("ND5000_TPE_SKIP_BRINGUP") != "1")
            {
                int nd = TypeThenExpect("nd-500", 3_000, "N500:", "ND-5000:");
                LiveLog($"after @nd-500 ({(nd >= 0 ? "entered" : "STALL")}): " + Tail(300));
                // #56 FIX: LOAD-CONTROL-STORE (037B CSLOA) is the octobus CS-load that makes SINTRAN
                // PATCH START_MESS into the control store, so ConfigureMailboxFromControlStore can set
                // the AUTHORITATIVE mailbox base (_mailboxFromControlStore=true) and suppress the sniff.
                // Without it the sniff latched a spurious 0xFFFF->0 at 0x800000 -> wrong base 0x7FFFF6.
                ReserveTrace("pre-load-cs");
                // CSLOA prompts for TWO things in order: "File name:" then "Start address:" (VERIFIED
                // 2026-08-23 from the live boot log). Typing the command bare and then sending the next
                // command made SET-ND-500-AVAILABLE get eaten as the file name ("File name:
                // SET-ND-500-AVAILABLE") and the whole bring-up silently derailed. Answer BOTH prompts:
                // file = (SYSTEM)CONTROL-STORE:DATA (262144 B / 128 pages, the ND-5800 microcode on the
                // K-pack boot disk, object 0256), start address = 0. The station echoes the LCS0 read-back
                // so the checksum passes; the load-bearing effect is that CSLOA culminates in STAMIC0
                // (ACCP 0x36), which wakes the parked CpuND5000UC tick loop so its idle loop can answer the
                // 3RMICV watchdog. [#56 2026-08-23]
                // CSLOA prompts for THREE things (VERIFIED 2026-08-23 vs live log + SINTRAN-Commands.md
                // :8432 `LOAD-CONTROL-STORE <file name>,<start address>,<number of words>`):
                //   File name:       -> (SYSTEM)CONTROL-STORE:DATA
                //   Start address:   -> 0  (octal CS load address, default 0)
                //   Number of words: -> 20000  (OCTAL; the doc default = 20000B = entire control store;
                //                       it is the read-back COMPARE count, which the station's echoed
                //                       read-back satisfies). MISSING THIS third answer was why the CS-load
                //                       errored ("SHOULD BE AN INTEGER") and NEVER RAN -> microword never
                //                       STAMIC0'd (uTicks=0) -> SEMICS could not run. [#56 2026-08-23]
                int lcsFn = TypeThenExpect("LOAD-CONTROL-STORE", 4_000, "File name:", "name:");
                LiveLog($"LOAD-CONTROL-STORE File-name prompt: {(lcsFn >= 0 ? "seen" : "NOT seen (timeout)")}");
                int lcsSa = TypeThenExpect("(SYSTEM)CONTROL-STORE:DATA", 6_000, "Start address:", "address:");
                LiveLog($"LOAD-CONTROL-STORE Start-address prompt: {(lcsSa >= 0 ? "seen" : "NOT seen (timeout)")}");
                int lcsNw = TypeThenExpect("0", 6_000, "Number of words:", "words:");   // start addr; await 3rd prompt
                LiveLog($"LOAD-CONTROL-STORE Number-of-words prompt: {(lcsNw >= 0 ? "seen" : "NOT seen (timeout)")}");
                Type("20000");   // number of words (octal, entire store) - CS-load runs after this
                // BOUNDED pump, NOT RunFor(6000): once STAMIC0 wakes the microword each pump can cost
                // ~3s (the microword idle spin), so a fixed 6000 = ~5 HOURS (the observed "stall").
                // Pump until the ND-5000: prompt returns (CS-load done) with a hard cap, logging the
                // microword Mpc/uTicks every 25 pumps so a slow phase reveals WHERE the microword sits
                // (idle anchor vs livelock elsewhere) instead of freezing invisibly. [#56 2026-08-23]
                PumpUntilPromptLogging("cs-load", 300);
                LiveLog("after LOAD-CONTROL-STORE: " + Tail(700));
                ReserveTrace("post-load-cs");
                Type("SET-ND-500-AVAILABLE");
                PumpUntilPromptLogging("set-available", 200);
                LiveLog("after SET-ND-500-AVAILABLE: " + Tail(500));
                ReserveTrace("post-set-available");
                TypeThenExpect("EXIT", 3_000, "@");
                LiveLog("after EXIT nd-500: " + Tail(200));
                _att.Station.ClearActivationCandidates();
            }

            // ---- start the TPE monitor. NOTE: at the SINTRAN '@' prompt you do NOT type '@'
            // (the '@' IS the prompt; a leading '@' means "execute a MODE file" and silently
            // returns). Run the :PROG by its (user)name. Marker-free discovery: type, let output
            // accumulate with RunFor, dump the tail - the exact TPE/SEMICS prompts are unknown. ----
            // Pump budgets are SMALL: a whole cold boot is ~129 pumps (1 pump ~= 200k ND-100
            // instr), so a few hundred pumps per command is generous. Oversizing them (4000+) made
            // the drive run for hours. [TPE oracle pump-budget fix 2026-08-22]
            Type("(ND5000-SEMICS)TPE-MON-100-B00");
            RunFor(600);
            LiveLog("after TPE-MON start: " + Tail(600));

            // ---- load the SEMICS test program (TPE command) ----
            Type("LOAD (ND5000-SEMICS)SEMICS");
            RunFor(400);
            LiveLog("after LOAD SEMICS: " + Tail(600));
            // #56: SEMICS entry does "reserve ND-5000 process" here - trace the watchdog/X5ACT path.
            ReserveTrace("post-LOAD");

            // ---- read system params + reserve test memory (may prompt yes/no) ----
            Type("INVESTIGATE-AND-RESERVE");
            RunFor(800);
            LiveLog("after INVESTIGATE-AND-RESERVE: " + Tail(1000));
            // The prompt is "Reserve all, parts or no (All/Parts/No):" - answer ALL (not YES).
            Type("ALL");
            RunFor(600);
            LiveLog("after ALL: " + Tail(800));
            ReserveTrace("post-ALL");

            // ---- run the microtest(s) (downloads microcode to the 5000 over ACCP + self-checks) ----
            // #56 2026-08-23 (Ronny): run ALL SEMICS microtests in ONE boot so we can LOG what the
            // microcode CPU does per test and later replay it on the macrocode CpuND500. Setting
            // ND5000_SEMICS_TEST=ALL loops every test; a single name (default IDA-VERIFY-B00) runs once.
            // Boot/CS-load/reserve happen ONCE above; only the RUN <name> step repeats per test.
            string[] allTests = {
                "ALU-VERIFY-B00", "ALU-CARD-B00", "MIC-REGISTER-B00", "MIC-SEQUENCE-B00",
                "CACHE-TEST-B00", "IAC-TEST-B00", "DAC-TEST-B00", "IDU-REGISTER-B00",
                "IDA-VERIFY-B00", "BOOSTER-TEST-B00", "DMM-REGISTER-B00", "IMM-REGISTER-B00",
                "MM-VERIFY-B00", "AAP1-2-TEST-B00", "AAP2-VERIFY-B00", "SEMICS-1-B00"
            };
            bool runAll = string.Equals(test, "ALL", StringComparison.OrdinalIgnoreCase);
            int nTests = runAll ? allTests.Length : 1;
            for (int ti = 0; ti < nTests; ti++)
            {
                string tname = runAll ? allTests[ti] : test;
                LiveLog($"===== SEMICS microtest [{ti + 1}/{nTests}] {tname} =====");
                // MEASURED 2026-08-23: TPE's RUN asks a "Test system:" SUB-PROMPT before it takes the
                // test name. The old blind `Type("RUN"); RunFor(400); Type(tname); RunFor(3_000)` left the
                // log ending at "TPE>RUN / Test system:" with no way to tell whether the name had been
                // answered or the test was simply slow - and 3000 blind pumps ate the whole hang budget.
                // Now: wait for the sub-prompt, answer it, then pump until TPE> returns (test finished),
                // logging progress throughout so a slow test is visible instead of silent. [#56]
                // MEASURED 2026-08-23: TPE's RUN is a THREE-part dialogue, not two:
                //   1. "Test system: "            -> the test-system name (ALU-VERIFY-B00)
                //   2. "Test no. (1 to N dec): "  -> a DECIMAL test number within the system
                //   3. ...only then does the test actually start and TPE> eventually return.
                // Missing step 2 looked exactly like a hang/microcode stall: TPE echoed and ACCEPTED the
                // name, then sat silently on the unanswered number prompt while uTicks stayed frozen
                // (the 5000 is never started, so of course it never ticks). N is read out of the loaded
                // test system and DIFFERS per system, so parse it from the prompt instead of hardcoding.
                Type("RUN");
                PumpUntilMarkerLogging($"run-{tname}", 400, "Test system:", "TPE>");
                LiveLog($"after RUN ({tname}): " + Tail(600));
                int atNo = ConsoleLength();
                Type(tname);
                PumpUntilMarkerLogging($"testno-{tname}", 400, "Test no.", "TPE>");
                int maxNo = ParseTestNoMax(ConsoleText(), atNo);
                LiveLog($"[{tname}] test-number prompt range parsed: 1..{maxNo}");
                // Which sub-test(s) to run: default 1 (proves execution); ND5000_TEST_NO=ALL runs 1..N.
                string tnoEnv = Environment.GetEnvironmentVariable("ND5000_TEST_NO");
                bool allNos = string.Equals(tnoEnv, "ALL", StringComparison.OrdinalIgnoreCase);
                int firstNo = 1, lastNo = 1;
                if (allNos) lastNo = maxNo;
                else if (!string.IsNullOrEmpty(tnoEnv) && int.TryParse(tnoEnv, out int oneNo)) { firstNo = oneNo; lastNo = oneNo; }
                for (int n = firstNo; n <= lastNo; n++)
                {
                    // The dialogue for sub-test n is already mid-flight for the FIRST n (RUN + name were
                    // typed above to discover the range); DriveTpeDialogue picks it up from whatever
                    // prompt is currently pending and answers the rest. Cap 600: ~2.2 s/pump here, so a
                    // bigger cap would blow the hang budget before the console dump is ever written.
                    if (n > firstNo) Type("RUN");
                    int done = DriveTpeDialogue($"exec-{tname}-no{n}", tname, n, 600);
                    LiveLog($"after {tname} test no.{n} (finished={(done >= 0 ? done + " pumps" : "CAP/no TPE> prompt")}): " + Tail(2000));
                    LiveLog(MicroStateLine($"post-run-{tname}-no{n}"));
                    // DUMP THE ACCP TRAFFIC around the freeze. When the microword halts on a SEMICS
                    // CHECKPOINT (a STOP microword) the whole thing deadlocks: the CPU is stopped, and
                    // TPE on the ND-100 also stops printing. The open question is WHICH side is waiting -
                    // does TPE poll/CONTMIC and we ignore it, or does TPE never learn the CPU halted (so
                    // it never sends anything) because nothing reports the STOP back to the ACCP? The
                    // microword state counters cannot answer that: AIBcmd counts only CPU->ACCP words,
                    // never host->station commands. This log records BOTH directions, so it settles it.
                    // [#56 2026-08-23]
                    var accp = _att.Station.SnapshotAccpExchangeLog();
                    int fromIdx = accp.Length > 40 ? accp.Length - 40 : 0;
                    LiveLog($"[accp-log post-run-{tname}-no{n}] total={accp.Length}, last {accp.Length - fromIdx}:");
                    for (int k = fromIdx; k < accp.Length; k++) LiveLog("   " + accp[k]);
                }
                // per-test microword + mailbox snapshot so we can learn what each test made the
                // microcode CPU do (register/ACCP/octobus activity) for the macrocode replay. [#56]
                ReserveTrace($"post-run-{tname}");
                LiveLog(MicroStateLine($"post-run-{tname}"));
            }

            LiveLog("===== FULL CONSOLE TAIL ====="); LiveLog(Tail(4000));
            Assert.Pass("captured TPE/SEMICS console transcript (discovery run)");
        }

        /// <summary>
        /// #56 disambiguating trace: did SINTRAN's watchdog/reserve X5ACT writes land at the cell the
        /// microcode's INIT-derived comm block polls (ExtBlockBase+0x0A), and did the microcode poll?
        /// A candidate flagged *X5ACT-MATCH* == base match -> microcode-walk bug; none matching ->
        /// base-derivation mismatch. servicePolls/lastWalk show what our side did. [#56 2026-08-22]
        /// </summary>
        private void ReserveTrace(string when)
        {
            var st = _att.Station;
            uint x5act = st.ExtBlockBase + 0x0A;
            var cands = st.SnapshotActivationCandidates();
            var sb = new StringBuilder($"[reserve-trace {when}] ExtBlockBase=0x{st.ExtBlockBase:X8} "
                + $"X5ACT@0x{x5act:X8} servicePolls={st.DbgServicePolls} lastWalk=[{st.DbgLastWalk}] "
                + $"activationWrites={cands.Count}");
            // Frequency histogram: the HOTTEST address is SINTRAN's real X5ACT doorbell/poll cell,
            // which pins the true mailbox base (ext = hottest - 0x0A). [#56 base decode 2026-08-22]
            var freq = new System.Collections.Generic.Dictionary<uint, int>();
            for (int i = 0; i < cands.Count; i++)
                freq[cands[i].Addr] = freq.TryGetValue(cands[i].Addr, out int c) ? c + 1 : 1;
            var top = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(freq);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));
            sb.Append($" distinct={freq.Count} top:");
            for (int i = 0; i < top.Count && i < 12; i++)
                sb.Append($" 0x{top[i].Key:X8}x{top[i].Value}(ext?0x{top[i].Key - 0x0A:X8})");
            LiveLog(sb.ToString());
            // #56 base decode 2026-08-23: the UNFILTERED histogram above is dominated by MESSBUFF/message-
            // cell CLEARS (writes-to-0 that were NOT 0xFFFF before). A 0xFFFF->0 transition (WasMinusOne)
            // is necessary but NOT sufficient to be X5ACT: XMSINIT inits MANY cells to -1 that later clear
            // to 0 (X5PRO, X5BTI, message LINK/SENDER), and SEMICS INVESTIGATE-AND-RESERVE fills a
            // reserve/message block near the top of the 8MB window that ALSO clears -1->0 (e.g. 0x00C068xx).
            // The retired sniff latched exactly this noise. GEOMETRY FILTER (2nd-forensic-agent verdict
            // 2026-08-23): a real ext base = 5FPMAILBOX<<11 (page-aligned) + SAMSON_CPU*256, so the ext
            // base is 256-BYTE ALIGNED and X5ACT = ext + 0x0A. Require (addr - 0x0A) & 0xFF == 0 before
            // calling a 0xFFFF->0 write an X5ACT doorbell. This keeps the genuine 0x42890A (ext 0x428900,
            // aligned) and drops the false-positive 0xC06806 (ext 0xC067FC, 0xFC-misaligned = SEMICS
            // reserve cell, NOT the CPU ext block). [#56 base-classifier fix]
            // CORRECTED 2026-08-23: the earlier filter also required the derived ext base to be
            // 256-BYTE ALIGNED (((Addr-0x0A) & 0xFF) == 0). THAT PREMISE IS WRONG. SINTRAN's real ext
            // base on the K pack is 0xB90610, and 0xB90610 & 0xFF = 0x10 - NOT 256-aligned. The
            // alignment test therefore REJECTED THE GENUINE X5ACT doorbell at 0xB9061A and reported
            // count=0 even when the base was correct (an empty result that describes the FILTER, not
            // the machine). Match instead on: a 0xFFFF->0 write (WasMinusOne) landing EXACTLY at the
            // known doorbell cell ExtBlockBase+0x0A. That needs no geometry guess at all. Keep the
            // full 0xFFFF->0 set too (mfreqAny) so a base mismatch is still visible rather than hidden
            // behind a zero. [#56 classifier correction]
            var mfreq = new System.Collections.Generic.Dictionary<uint, int>();
            var mfreqAny = new System.Collections.Generic.Dictionary<uint, int>();
            for (int i = 0; i < cands.Count; i++)
            {
                if (!cands[i].WasMinusOne) continue;
                mfreqAny[cands[i].Addr] = mfreqAny.TryGetValue(cands[i].Addr, out int ca) ? ca + 1 : 1;
                if (cands[i].Addr == x5act)
                    mfreq[cands[i].Addr] = mfreq.TryGetValue(cands[i].Addr, out int c) ? c + 1 : 1;
            }
            // Every 0xFFFF->0 write, whatever the address: if the doorbell list is empty but THIS is
            // not, the base is wrong (the hottest entry names the base SINTRAN really uses).
            var anyTop = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(mfreqAny);
            anyTop.Sort((a, b) => b.Value.CompareTo(a.Value));
            var asb = new StringBuilder($"[reserve-trace {when}] ALL 0xFFFF->0 writes: count={anyTop.Count} distinct:");
            for (int i = 0; i < anyTop.Count && i < 12; i++)
                asb.Append($" 0x{anyTop[i].Key:X8}x{anyTop[i].Value}(ext?0x{anyTop[i].Key - 0x0A:X8})");
            LiveLog(asb.ToString());
            var mtop = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(mfreq);
            mtop.Sort((a, b) => b.Value.CompareTo(a.Value));
            var msb = new StringBuilder($"[reserve-trace {when}] X5ACT doorbell hits (0xFFFF->0 AT ExtBlockBase+0x0A=0x{x5act:X8}): count={mtop.Count} distinct:");
            for (int i = 0; i < mtop.Count && i < 16; i++)
                msb.Append($" 0x{mtop[i].Key:X8}x{mtop[i].Value}(ext?0x{mtop[i].Key - 0x0A:X8})");
            LiveLog(msb.ToString());
            LiveLog(MicroStateLine("  micro@" + when));
        }

        /// <summary>Last n chars of the captured console, for transcript dumps.</summary>
        private string Tail(int n)
        {
            string s = ConsoleText();
            return s.Length <= n ? s : s.Substring(s.Length - n);
        }
    }
}
