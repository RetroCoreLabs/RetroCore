//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Sintran
{
    /// <summary>
    /// NC object-output-path diagnostic (cross-emulator alignment with nd500x).
    ///
    /// Drives NC A06 through a full CHECK + GENERATE-CODE + EXIT and captures the file-op
    /// MON trace (OPEN / WFILE / RFILE / SMAX / RMAX / MDLFI / UECOM / CLOSE / ROBJE / CRALF)
    /// so we can answer the C side's questions about where the object image lands:
    ///   Q1: which file number does NC WFILE the object image to (auto scratch-64 = 0x40, or a
    ///       file NC explicitly OPENs, e.g. "SCRATCH-00001:NRF")?
    ///   Q2: what MON sequence runs AFTER the last object WFILE up to 0B LEAVE (is there a
    ///       scratch -> BOUT transfer, or none)?
    /// and to observe the end state of GUEST/BOUT.NRF (the C side sees it left at 0 bytes).
    ///
    /// Marked [Explicit] because it runs NC to ~1.9M instructions (seconds-to-minutes) and is a
    /// manual diagnostic, not part of the fast suite. Run with:
    ///   dotnet test --filter "FullyQualifiedName~TestNC_ObjectOutputPath"
    /// </summary>
    [TestFixture]
    [Explicit("Long NC drive (~1.9M instructions). Run by removing [Explicit] then filtering, " +
              "since dotnet test --filter cannot select NUnit [Explicit] tests.")]
    [Category("ND500")]
    [Category("NCDrive")]
    public class TestNC_ObjectOutputPath
    {
        // NC A06 DOM (same path used by the other NC harnesses).
        private static string GetNcDomFile()
        {
            string windowsPath = @"D:\ND\500\FraTor\nc\nc-a06.dom";
            string linuxPath = "/mnt/d/ND/500/FraTor/nc/nc-a06.dom";
            return File.Exists(windowsPath) ? windowsPath : linuxPath;
        }

        private static readonly string NC_DOM_FILE = GetNcDomFile();

        // Cap well above the C side's clean-exit anchor (they LEAVE at instr 1,902,382).
        private const long MAX_INSTRUCTIONS = 4_000_000;

        private CpuND500 _cpu;
        private SystemBusAdapter _systemBus;
        private GenericMachineMemory _mem;
        private QueuedConsoleIO _console;
        private string _scratchBase;

        // File-op MON log lines captured from the logger (Machine level, Event destination).
        private readonly List<string> _fileOpLog = new List<string>();
        // Full MON-number sequence (for the "after last WFILE" question).
        private readonly List<int> _monSeq = new List<int>();

        // Tags our MON handlers emit at Machine level; we keep only these lines.
        private static readonly string[] FileOpTags =
        {
            "[OPEN", "[WFILE", "[RFILE", "[SMAX", "[RMAX", "[MDLFI",
            "[UECOM", "[CLOSE", "[ROBJE", "[CRALF", "[MOINF"
        };

        private void OnLog(Logger.CoreLogMessage msg)
        {
            string line = msg?.LogMessage;
            if (string.IsNullOrEmpty(line)) return;
            for (int i = 0; i < FileOpTags.Length; i++)
            {
                if (line.Contains(FileOpTags[i]))
                {
                    if (_fileOpLog.Count < 4000) _fileOpLog.Add(line.TrimEnd());
                    return;
                }
            }
        }

        private void OnMon(int monNumber, string name, bool success)
        {
            _monSeq.Add(monNumber);
        }

        [SetUp]
        public void Setup()
        {
            // Route Machine-level logs to the event so OnLog can harvest the file-op lines.
            Logger.EnableLogger(Logger.LogLevel.Machine, Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += OnLog;

            // Pin the SINTRAN clock so timestamps/elapsed-time formatting are deterministic.
            global::RetroCore.CPU.ND500.Sintran.SintranEmulation.DeterministicClock =
                new DateTime(1990, 1, 1, 12, 0, 0, DateTimeKind.Utc);

            _mem = new GenericMachineMemory(16 * 1024 * 1024);
            _systemBus = new SystemBusAdapter(_mem);
            _mem.SetEndian(Endian.BigEndian);

            _cpu = new CpuND500(new Registers(), _systemBus);
            _console = new QueuedConsoleIO();

            // SINTRAN files resolve to {base}/USER/NAME.EXT (USER defaults to GUEST).
            _scratchBase = Path.Combine(Path.GetTempPath(), "nd500-nc-objpath-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_scratchBase, "GUEST"));
            // Minimal source NC A06 accepts and that reaches codegen (setit(){} compiles clean).
            File.WriteAllText(Path.Combine(_scratchBase, "GUEST", "B.C"), "setit(){}\n");

            if (_cpu.SintranEmulation != null)
            {
                _cpu.SintranEmulation.ConsoleIO = _console;
                _cpu.SintranEmulation.FileBaseDirectory = _scratchBase;
                _cpu.SintranEmulation.OnMonitorCallExecuted += OnMon;
            }
        }

        [TearDown]
        public void TearDown()
        {
            Logger.OnLogDebugMessage -= OnLog;
            if (_cpu?.SintranEmulation != null)
            {
                _cpu.SintranEmulation.OnMonitorCallExecuted -= OnMon;
                _cpu.SintranEmulation.Shutdown();
            }
            try
            {
                if (!string.IsNullOrEmpty(_scratchBase) && Directory.Exists(_scratchBase))
                    Directory.Delete(_scratchBase, recursive: true);
            }
            catch { /* best effort */ }
        }

        [Test]
        public void Capture_ObjectOutput_MonTrace()
        {
            if (!File.Exists(NC_DOM_FILE))
            {
                Assert.Inconclusive($"NC DOM file not found: {NC_DOM_FILE}");
                return;
            }

            // Full drive: check, generate object, exit. EXIT lets NC reach MON 0B LEAVE before
            // the queued input drains (QueuedConsoleIO returns EOF on drain -> no busy-spin).
            _console.QueueInput("check B,B,B\rgenerate-code B,BOUT\rexit\r");

            _cpu.LoadDOMFile(NC_DOM_FILE, targetDomain: 1, autoStart: true);

            long instr = 0;
            Exception crash = null;
            uint crashPc = 0;

            while (instr < MAX_INSTRUCTIONS &&
                   (_cpu.CpuRegisters.stopMode & (StopMode.CRASHED | StopMode.HALT)) == 0)
            {
                uint pcBefore = _cpu.Registers.PC;
                try
                {
                    _cpu.ExecuteOneClockCycle(false);
                }
                catch (Exception ex)
                {
                    crash = ex;
                    crashPc = pcBefore;
                    break;
                }
                instr++;

                if (instr % 250_000 == 0)
                    TestContext.WriteLine($"  ... {instr:N0} instr, PC=0x{_cpu.Registers.PC:X8}, file-op lines: {_fileOpLog.Count}");
            }

            // ---------------- Report ----------------
            TestContext.WriteLine("\n═══════════════════════════════════════════════════════");
            TestContext.WriteLine("  NC OBJECT-OUTPUT PATH — RESULT");
            TestContext.WriteLine("═══════════════════════════════════════════════════════");
            TestContext.WriteLine($"Instructions executed: {instr:N0}");
            TestContext.WriteLine($"Final PC: 0x{_cpu.Registers.PC:X8}, StopMode: {_cpu.CpuRegisters.stopMode}");
            if (crash != null)
                TestContext.WriteLine($"Stopped by exception at PC 0x{crashPc:X8}: {crash.GetType().Name}: {crash.Message}");

            // Did NC reach LEAVE (MON 0B)?
            bool sawLeave = _monSeq.Contains(0);
            TestContext.WriteLine($"MON 0B LEAVE seen: {sawLeave}   (total MON calls: {_monSeq.Count})");

            // Q1/Q2: the file-op MON trace in order.
            TestContext.WriteLine("\n--- File-op MON trace (OPEN/WFILE/RFILE/SMAX/RMAX/MDLFI/UECOM/CLOSE/ROBJE/CRALF) ---");
            for (int i = 0; i < _fileOpLog.Count; i++)
                TestContext.WriteLine(_fileOpLog[i]);

            // End state of the output file the C side reports as 0 bytes.
            string boutPath = Path.Combine(_scratchBase, "GUEST", "BOUT.NRF");
            TestContext.WriteLine("\n--- Output / scratch files on disk (GUEST) ---");
            string guestDir = Path.Combine(_scratchBase, "GUEST");
            if (Directory.Exists(guestDir))
            {
                string[] files = Directory.GetFiles(guestDir);
                for (int i = 0; i < files.Length; i++)
                {
                    var fi = new FileInfo(files[i]);
                    TestContext.WriteLine($"  {fi.Name,-24} {fi.Length,10:N0} bytes");
                }
            }
            long boutLen = File.Exists(boutPath) ? new FileInfo(boutPath).Length : -1;
            TestContext.WriteLine($"\nBOUT.NRF length: {(boutLen < 0 ? "(not created)" : boutLen.ToString("N0") + " bytes")}");

            Assert.Pass($"Captured object-path trace: {_fileOpLog.Count} file-op lines, " +
                        $"BOUT.NRF={(boutLen < 0 ? "absent" : boutLen + "B")}, LEAVE={sawLeave}.");
        }
    }
}

#endif
