//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100EthernetIIOracleDramDumpTests.cs
// PURPOSE: Capture BYTE-EXACT ground-truth card DRAM from the WORKING real-68K
//          ND Ethernet II controller oracle (NDBusEthernetII) after a successful
//          SINTRAN START-NETWORK-SERVER (ENNS0), so the native C# High-Level-
//          Emulation card (NDBusEthernetIIHle) can be validated to reproduce it.
//
//   This harness is a DIRECT clone of Nd100SintranEthernetIIBootHarnessTests
//   (the oracle boot harness): same machine build (ND100CX / MMS2 / FPP48 /
//   4 MB, device add FX 0 / SMD 0 / TERM 5 / TERM 6 / ETH 0 / HDLC 1), same raw
//   block-0 boot of BIGDISK0-L, same wall-clock RTC pacing, same login ladder
//   (ESC -> user 'system' -> empty password -> '@'), and the same LIVE-VERIFIED
//   XMSG + ENNS0 bring-up ladder that reaches
//       "** XROUT: Network server ENNS0 started, sysid 9800 **".
//
//   The ONLY thing added here is a DRAM dumper: after boot/login (PRE-ENNS0) and
//   again after the ENNS0 bring-up completes (POST-ENNS0), the 68K card DRAM is
//   snapshotted at four regions and written, address-labelled, as hex bytes to
//   oracle-dram-dump.txt. Two dumps let us diff exactly what ENNS0 changed.
//
//   The card DRAM is read via the PUBLIC, non-trapping path
//   _eth.DeviceRAM.ReadZ(offset) - MemoryBase.ReadZ treats its argument as an
//   OFFSET from the start of the card RAM (the 0x400 / 0x10000 / 0x18000 /
//   0x1885E addresses in the ND Ethernet II firmware map). This is the same raw
//   byte view the controller's own [68K-RX] instrumentation uses (RawDramWord),
//   and it never routes through the 68K memory map (so it cannot raise the
//   Cpu68KTrapException a live memoryMap.ReadWord could).
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test Emulated.Tests --filter "FullyQualifiedName~Nd100EthernetIIOracleDramDumpTests"
//
// The BIGDISK0-L image is READ (never written - AttachDeviceFile mounts from an
// in-memory copy). If the image is absent/locked the test is Ignored.
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine; // MachineEnvironment
using RetroCore.Buses.NDBus;   // NDBusEthernetII, NDBusRTC
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;               // Numeric, Logger
using RetroCore.Machines.ND100; // ND100Machine
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    // One instance per test. NUnit otherwise runs every test of the class on ONE instance, and
    // this class keeps per-boot state in instance fields (the console text, _pumpedOnce, the
    // machine): the second test then found the FIRST boot's "SINTRAN III RUNNING" at once,
    // started its machine at address 0 instead of the boot address, and sent ESC to a
    // machine that had not booted - "ESC -> ENTER" failed for every test after the first
    // one in a class run, while each passed alone (measured 2026-11-23).
    [FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
    [NonParallelizable] // boots a full machine on wall-clock-paced RTC; parallel runs starve the timing
    [Explicit("Long-running full-system boot: boots SINTRAN III L from BIGDISK0-L, drives ENNS0 on the real-68K Ethernet II oracle, and dumps card DRAM PRE/POST-ENNS0")]
    public class Nd100EthernetIIOracleDramDumpTests
    {
        // The boot pack used by the ETHII-SINTRAN CLI label. READ-ONLY here: we mount an
        // in-memory copy, so SINTRAN's boot/login writes never reach the file.
        // Overridable so the harness is not tied to one machine's drive letter: set
        // RETROCORE_BIGDISK0L to point at your own copy. Falls back to the original D:\ location.
        private static readonly string ImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L.IMG");

        // 4 MB RAM - REQUIRED: XMSG will not RT-load under the old 512 KB config.
        private const uint MemoryKB = 4096;

        private const int BatchCycles = 2_000_000;
        private const char ESC = (char)0x1B;

        // Where the DRAM dump + console transcript land (this session's scratchpad).
        // Was hardcoded to one session's scratch folder, which went stale as soon as that session
        // ended. Set RETROCORE_SCRATCH to redirect; otherwise a stable per-user temp folder.
        private static readonly string ScratchDir =
            Environment.GetEnvironmentVariable("RETROCORE_SCRATCH")
            ?? Path.Combine(Path.GetTempPath(), "retrocore-ethii");
        private static readonly string DumpPath = Path.Combine(ScratchDir, "oracle-dram-dump.txt");
        private static readonly string ConsolePath = Path.Combine(ScratchDir, "oracle-dram-console.txt");

        // Device-level log for JUST the decisive start-net-server command (see BRACKET below).
        private static readonly string DeviceLogPath = Path.Combine(ScratchDir, "oracle-startnet-device.txt");

        // The four card-DRAM regions to snapshot (start offset, end offset EXCLUSIVE),
        // as OFFSETS from the start of the 68K card DRAM (what MemoryBase.ReadZ takes).
        //   0x00000400 - 0x00000500  low mailbox / monitor postbox / context save
        //   0x00010000 - 0x00011000  uploaded self-test overlay + result region
        //   0x00018000 - 0x00018900  networking command ring / pool / station
        //   0x0001885e - 0x00018870  station MAC
        private static readonly (uint Start, uint End, string Label)[] Regions = new (uint, uint, string)[]
        {
            (0x00000400u, 0x00000500u, "low mailbox / monitor postbox / context save"),
            (0x00010000u, 0x00011000u, "uploaded self-test overlay + result region"),
            (0x00018000u, 0x00018900u, "networking command ring / pool / station"),
            (0x0001885Eu, 0x00018870u, "station MAC"),
        };

        // POST-ONLY extension regions: the low-mailbox pointer table at 0x4CC references
        // sub-structures OUTSIDE the four base regions above. These are the targets the
        // ND-100 PISTA driver dereferences (0x0A8E / 0x0BB6 in low DRAM, plus the postbox
        // pointers at 0x418/0x41C/0x420/0x424). Dumped only in the POST-ENNS0 snapshot.
        private static readonly (uint Start, uint End, string Label)[] ExtraRegions = new (uint, uint, string)[]
        {
            (0x00000000u, 0x00001000u, "full low DRAM (reset vectors + 0x0A8E / 0x0BB6 pointer-table targets)"),
            (0x00019A00u, 0x00019B00u, "target of long @0x418=0x00019A1E and @0x41C=0x00019A66"),
            (0x0002D300u, 0x0002D400u, "target of long @0x420=0x0002D350"),
            (0x00066380u, 0x00066480u, "target of long @0x424=0x000663DC"),

            // The deferred-send state decoded 2026-07-28. The flusher at 0xB2C4-0xB466 drains four
            // pending-list heads, each guarded by a tst.l: 0x1A2B0, 0x1A2B4, 0x1A2B8 and - the one
            // that matters for transmit - 0x1A2BC, which it sends to the DATA queue object 0x18848
            // via POSI_SEND (0x8AC8) and then clears. 0x1A2C8/0x1A2CC are the local deferred lists
            // POSI_SEND falls back to, selected by 0x1A2D0. Dumped so a transmit test can see the
            // real resting values instead of assuming they are zero.
            (0x0001A280u, 0x0001A300u, "deferred-send pending heads 0x1A2B0/B4/B8/BC + defer lists 0x1A2C8/CC + mode 0x1A2D0"),
        };

        private ND100Machine _machine = null!;
        private NDBusEthernetII _eth = null!;   // the real-68K oracle controller (thumbwheel 0)
        private NDBusEthernetII? _eth2;         // optional second controller (thumbwheel 1)

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();

        private StreamWriter? _dump;

        // Device-log writer + arm flag, used only around the decisive start-net-server command.
        private StreamWriter? _dev;
        private bool _devArmed;
        private readonly object _devLock = new object();

        private int _bootAddress;
        private bool _pumpedOnce;

        [SetUp]
        public void Setup()
        {
            Directory.CreateDirectory(ScratchDir);

            // Read the pack into memory FIRST (a locked/absent file => Ignore, never a red fail).
            byte[] data;
            try
            {
                data = File.ReadAllBytes(ImagePath);
            }
            catch (Exception ex)
            {
                Assert.Ignore($"BIGDISK0-L not readable at '{ImagePath}' ({ex.GetType().Name}: {ex.Message}) - " +
                              "close the running emulator or copy the image there first. Skipping.");
                return;
            }

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // keep the long boot quiet

            // "ND" defaults are ND100CX / MMS2 / FPP48 / 2 MB; only raise RAM to 4 MB.
            _machine = new ND100Machine(MachineEnvironment.Test);
            bool memSet = _machine.SetCpuConfigValue("memory", MemoryKB.ToString());
            Assert.That(memSet, Is.True, "failed to set 4 MB memory config");
            Assert.That(_machine.ApplyCpuConfig(), Is.True, "ApplyCpuConfig(4 MB) failed");

            // "device add FX 0 / SMD 0 / TERM 5 / TERM 6 / ETH 0 / HDLC 1" - mirrors ND100-ETH.
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("SMD", 0);   // -> controller bd0
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _eth = (NDBusEthernetII)_machine.CreateAndRegisterDevice("ETH", 0); // the oracle under test

            // Optional SECOND Ethernet II controller (thumbwheel 1, ident 140035, still level 12).
            // Off by default so every existing test sees the exact single-card machine it always
            // has; set RETROCORE_ETH_CARDS=2 to enable. Used by the two-controller MAC experiment.
            if (Environment.GetEnvironmentVariable("RETROCORE_ETH_CARDS") == "2")
                _eth2 = (NDBusEthernetII)_machine.CreateAndRegisterDevice("ETH", 1);
            _machine.CreateAndRegisterDevice("HDLC", 1);   // XMSG/XROUT needs an HDLC line present

            // Console capture (device 1, auto-created by the machine).
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // Mount the in-memory copy (non-destructive to the file), then raw block-0 boot.
            bool mounted = _machine.AttachDeviceFile("BD0", ImagePath, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount BIGDISK0-L on bd0: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");

            // The RTC runs on EMULATED time (CPU ticks), as in Nd100EthernetIIHleDramDumpTests, so the two
            // cards are compared on the same timing. Wall-clock pacing let SINTRAN's seconds drift against
            // the CPU-tick time the card side counts in, with host load (2026-11-23: start-net-server lost
            // the race with the HLE card's name registration in 1 of 5 runs). Login works on emulated time
            // (measured 3 of 3 on the HLE test, same pack and login steps).
            var devs = _machine.systemBus?.GetIODevices16();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                    if (devs[i] is NDBusRTC rtc) rtc.WallClockPacing = false;
            }
        }

        [TearDown]
        public void TearDown()
        {
            DisarmDeviceLog(); // safety: drop logging back to Error even if the test threw mid-bracket
            _dev?.Dispose(); _dev = null;   // explicit (NUnit1032: field disposed in [TearDown])
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
            try { _dump?.Flush(); _dump?.Dispose(); } catch { }
            _dump = null;
            try { File.WriteAllText(ConsolePath, ConsoleText()); } catch { }
        }

        // ── device-log bracket (Device-level logging around ONE command only) ──

        /// <summary>Raise the global Logger to Device level and route every Device/Machine line to the
        /// device-log file. Called ONLY just before the decisive start-net-server command so the whole
        /// boot/login/ladder stays quiet at Error.</summary>
        private void ArmDeviceLog()
        {
            if (_devArmed) return;
            _dev = new StreamWriter(DeviceLogPath, false) { AutoFlush = true };
            _dev.WriteLine($"# ORACLE (real-68K) device log for start-net-server,enns0 - {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += OnDeviceLog;
            _devArmed = true;
        }

        /// <summary>Drop logging back to the quiet Error level and close the device-log file.</summary>
        private void DisarmDeviceLog()
        {
            if (!_devArmed) return;
            Logger.OnLogDebugMessage -= OnDeviceLog;
            Logger.SetDestination(Logger.LogDestination.Disabled);
            Logger.SetLogLevel(Logger.LogLevel.Error);
            lock (_devLock) { try { _dev?.Flush(); _dev?.Dispose(); } catch { } _dev = null; }
            _devArmed = false;
        }

        private void OnDeviceLog(Logger.CoreLogMessage msg)
        {
            if ((int)msg.LogLevel < (int)Logger.LogLevel.Device) return;
            lock (_devLock) _dev?.WriteLine($"[{msg.LogTimeStamp:HH:mm:ss.fff}] {msg.LogMessage}");
        }

        // ── console plumbing ──

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock) _console.Append(c);
        }

        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        // ── machine driver ──

        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;
            _machine.Run(pc, BatchCycles);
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
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter) _machine.SerialDataOutput('\r');
        }

        /// <summary>Type one command and run a fixed settle window; echo produced console to the test out.</summary>
        private void Cmd(string cmd, int settleMs)
        {
            int at = ConsoleLength();
            Type(cmd);
            RunFor(settleMs);
            string tail = ConsoleText();
            string produced = tail.Length > at ? tail.Substring(at) : "(no output)";
            TestContext.Out.WriteLine($"[after '{cmd}']\r\n{produced}");
        }

        // ── DRAM dumper ──

        /// <summary>Read one big-endian byte straight from card DRAM at the given OFFSET (0-based from the
        /// start of the 68K card RAM). Non-trapping raw path, identical to the controller's own RawDramWord.</summary>
        private byte DramByte(uint offset) => _eth.DeviceRAM.ReadZ(offset);

        /// <summary>Write the given region set to the dump file under a phase label, as
        /// address + 16-hex-bytes-per-line + ASCII gutter. Long runs of all-zero lines are
        /// collapsed to a single "  * (N zero lines collapsed)" marker so the pointer-target
        /// regions stay readable. Plain for-loops (no LINQ, no foreach).</summary>
        private void DumpRegions(string phase, (uint Start, uint End, string Label)[] regions, bool writeBanner)
        {
            if (writeBanner)
            {
                _dump!.WriteLine();
                _dump.WriteLine("################################################################");
                _dump.WriteLine($"## {phase}  (68KRunning={_eth.Is68KRunning} memProbed={_eth.IsMemoryProbed})  {DateTime.Now:HH:mm:ss.fff}");
                _dump.WriteLine("################################################################");
            }

            var line = new StringBuilder(80);
            var ascii = new StringBuilder(16);

            for (int r = 0; r < regions.Length; r++)
            {
                uint start = regions[r].Start;
                uint end = regions[r].End;
                _dump!.WriteLine();
                _dump.WriteLine($"----- region 0x{start:X8} - 0x{end:X8}  ({regions[r].Label}) -----");

                int pendingZeroLines = 0; // run of all-zero 16-byte lines awaiting collapse
                for (uint addr = start; addr < end; addr += 16)
                {
                    // First pass over the 16 bytes: detect an all-zero line to collapse runs.
                    bool allZero = true;
                    for (uint b = 0; b < 16; b++)
                    {
                        uint cur = addr + b;
                        if (cur < end && DramByte(cur) != 0) { allZero = false; break; }
                    }

                    if (allZero)
                    {
                        pendingZeroLines++;
                        continue;
                    }

                    // Flush any collapsed zero run before emitting this non-zero line.
                    if (pendingZeroLines > 0)
                    {
                        _dump.WriteLine($"  * ({pendingZeroLines} zero line{(pendingZeroLines == 1 ? "" : "s")} collapsed)");
                        pendingZeroLines = 0;
                    }

                    line.Clear();
                    ascii.Clear();
                    line.Append($"0x{addr:X8}:");
                    for (uint b = 0; b < 16; b++)
                    {
                        uint cur = addr + b;
                        if (cur < end)
                        {
                            byte v = DramByte(cur);
                            line.Append(' ');
                            line.Append(v.ToString("X2"));
                            ascii.Append(v >= 0x20 && v < 0x7F ? (char)v : '.');
                        }
                        else
                        {
                            line.Append("   ");
                        }
                    }
                    line.Append("  |");
                    line.Append(ascii.ToString());
                    line.Append('|');
                    _dump.WriteLine(line.ToString());
                }

                if (pendingZeroLines > 0)
                    _dump.WriteLine($"  * ({pendingZeroLines} zero line{(pendingZeroLines == 1 ? "" : "s")} collapsed)");
            }
            _dump!.Flush();
        }

        // ─────────────────────────────────────────────────────────────────────
        // Boot -> login(system) -> DUMP PRE -> XMSG + ENNS0 bring-up -> DUMP POST.
        // ─────────────────────────────────────────────────────────────────────
        /// <summary>
        /// Boot SINTRAN, log in as SYSTEM, and run the LIVE-VERIFIED XMSG + ENNS0 bring-up ladder
        /// until the card is networking-live. Returns true if the XROUT "ENNS0 started" line was
        /// seen. Extracted from Boot_Login_EnnS0_DumpOracleDram so the transmit tests below can
        /// reuse the identical ladder instead of carrying a second copy of it.
        ///
        /// takePreSnapshot: when true (the dump test) a PRE-ENNS0 region snapshot is written into
        /// the dump file partway through. The transmit tests pass false - they have no dump file.
        /// </summary>
        private bool BootLoginAndStartEnns0(bool takePreSnapshot, bool wan = true, bool useRtEnns0 = true)
        {
            // 1) Boot to the SINTRAN banner.
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            // 2) Wake login and log in as SYSTEM with an empty password.
            //
            // ONE BOOT PER PROCESS - MEASURED 2026-07-29.
            //
            // Every test in this fixture boots a full ND100Machine, and the previous machine is
            // never disposed: its wall-clock-paced RTC threads keep running. Running two of these
            // tests in a single `dotnet test` invocation does NOT work - the second boot reaches
            // "SINTRAN III RUNNING" but login never answers the ESC, and the test host then
            // CRASHES outright. Retrying the ESC (4 attempts, below) does not rescue it; that was
            // tried and the host still died.
            //
            // So run these tests ONE PER INVOCATION, e.g.
            //   dotnet test --filter "FullyQualifiedName~Transmit_DixFrame_IsEmittedByTheLance"
            //   dotnet test --filter "FullyQualifiedName~Transmit_8023Frame_FirmwareWritesTheLengthField"
            // Both pass individually. The retry is kept only because it is harmless and absorbs
            // ordinary first-boot jitter.
            RunFor(1000);
            bool loginAwake = false;
            for (int attempt = 0; attempt < 4 && !loginAwake; attempt++)
            {
                _machine.SerialDataOutput(ESC);
                loginAwake = RunUntilAny(ConsoleLength(), 15_000, "ENTER") >= 0;
                if (!loginAwake)
                    TestContext.Progress.WriteLine($"ESC attempt {attempt + 1} did not wake login - retrying");
            }
            Assert.That(loginAwake, Is.True,
                "ESC should wake the login prompt (ENTER) within 4 attempts");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type(""); // empty password, just CR
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            // 3) PRE-ENNS0 snapshot: right after boot/login, before the network server is started.
            if (takePreSnapshot) DumpRegions("PRE-ENNS0", Regions, writeBanner: true);

            // 4) LIVE-VERIFIED XMSG + Ethernet-server bring-up ladder (Ronny 2026-07-23), identical
            //    to the oracle boot harness. Reaches
            //    "** XROUT: Network server ENNS0 started, sysid 9800 **".
            Cmd("sin", 4_000);                       // enter SINTRAN service program
            Cmd("start-x", 10_000);                  // start XMSG
            Cmd("exit", 4_000);                      // leave service program
            // BRACKET START (moved earlier): arm Device-level logging BEFORE rt-enns0 so the whole
            // card-readiness handshake (POSU 3-step postbox dialogue) through start-net-server is captured.
            ArmDeviceLog();
            // rt-enns0 is optional: X-C auto-starts the ENNS0 RT program when start-net-server runs.
            // The LAN capture path (useRtEnns0=false) omits it to mirror the HLE recipe exactly.
            if (useRtEnns0)
                Cmd("rt enns0", 6_000);              // RT-load the Ethernet network server
            Cmd("x", 6_000);                          // enter the XMSG command program (X-C:)
            Cmd("DEF-REMOTE,,D100 100", 3_000);
            Cmd("DEF-REMOTE,,D102 102", 3_000);
            Cmd("DEF-REMOTE,,D103 103", 3_000);
            Cmd("DEFINE-REMOTE,,D2XX  17848", 3_000);
            Cmd("DEFINE-REMOTE,,A101  23772", 3_000);
            Cmd("DEFINE-REMOTE,,A102  21190", 3_000);
            Cmd("DEFINE-REMOTE,,A103  22979", 3_000);

            // The decisive command: start ENNS0 (WAN=Y). Wait for the XROUT success line.
            // Device logging was armed earlier (before rt-enns0); it is disarmed after this settle so the
            // whole rt-enns0 -> start-net-server span (incl. the card-readiness handshake) is captured.
            int atStart = ConsoleLength();
            // 65s settle: the card's burst-2 response (interactive server bring-up) lands ~51s after
            // burst 1, so 15s was too short to reliably capture the final "started" line / any trace error.
            // WAN=Y (X.25/PDN) is the recorded path; WAN=N (LAN/Ethernet) is what the HLE recipe uses.
            Cmd($"start-net-server,enns0,,,{(wan ? "Y" : "N")}", 65_000);
            // NOTE: device logging stays ARMED past start-net-server, through DEFINE-NETWORK-CONNECTION and
            // the routing commands below, so the real card's PIL=12 XMSG conversation for the *XM-ENNS0
            // connection letter (the exact command the HLE hangs on) lands in the oracle device log.
            bool started = ConsoleText().Length > atStart &&
                           ConsoleText().Substring(atStart).Contains("ENNS0 started");
            TestContext.Out.WriteLine(started
                ? "ENNS0 reported STARTED (XROUT success line seen)."
                : "ENNS0 success line NOT seen - dumping POST state anyway for analysis.");

            Cmd("DEFINE-NETWORK-CONNECTION D2XX,ENNS0,,0,0,0,0", 4_000);
            Cmd("DEFINE-SYSTEM-ROUTE,,A101 D2XX", 3_000);
            Cmd("DEFINE-SYSTEM-ROUTE,,A102 D2XX", 3_000);
            Cmd("DEFINE-SYSTEM-ROUTE,,A103 D2XX", 3_000);
            // ND-100 physical memory just before the routing list, for comparing XROUT's tables between the cards.
            Nd100PhysicalMemoryDump.Write(_machine.Dbg_Cpu, MemoryKB * 512, Path.Combine(ScratchDir, "oracle-nd100-memory.bin"));
            Cmd("List-Routing-Info,,,", 10_000);
            DisarmDeviceLog();   // whole start-net-server + DEFINE-NETWORK-CONNECTION + routing span captured

            // Settle so the ENNS0 startup / routing exchange fully lands in the firmware state.
            RunFor(15_000);
            return started;
        }

        [Test]
        public void Boot_Login_EnnS0_DumpOracleDram()
        {
            _dump = new StreamWriter(DumpPath, false) { AutoFlush = true };
            _dump.WriteLine($"# ND Ethernet II ORACLE (real-68K) card DRAM dump - {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            _dump.WriteLine($"# machine: ND100CX / MMS2 / FPP48 / {MemoryKB} KB; image {ImagePath}");
            _dump.WriteLine("# offsets are 0-based from the start of the card DRAM (MemoryBase.ReadZ).");

            bool started = BootLoginAndStartEnns0(takePreSnapshot: true);

            // 5) POST-ENNS0 snapshot: the final networking-live card DRAM state. The four base
            //    regions first, then the pointer-table-target extension regions (0x0000 low DRAM,
            //    0x19A00, 0x2D300, 0x66380) appended under the SAME POST banner.
            DumpRegions($"POST-ENNS0 (started={started})", Regions, writeBanner: true);
            _dump.WriteLine();
            _dump.WriteLine("===== POST-ENNS0 EXTENSION: low-mailbox pointer-table (0x4CC) targets =====");
            DumpRegions($"POST-ENNS0 (started={started})", ExtraRegions, writeBanner: false);

            _dump.Flush();
            TestContext.Out.WriteLine($"DRAM dump written to: {DumpPath}");
            TestContext.Out.WriteLine($"Console transcript written to: {ConsolePath}");

            // The deliverable is the dump file; assert only that it was produced.
            Assert.That(File.Exists(DumpPath), Is.True, "oracle DRAM dump file was not written");
        }

        // ================================================================================
        // MODE-WORD (Ethernet II / DIX) EXPERIMENT
        //
        // The firmware has a mode word at 0x1888A. The RE of XMTRINGAPPEND (68K 0x6054)
        // says it decides how the MAC header is built - and, critically, that the header is
        // built BACKWARDS from the host's data:
        //
        //   mode != 0  802.3:  header start = base + hdrlen - 14
        //                      the firmware WRITES descriptor.totallen into frame bytes
        //                      12-13 as an IEEE 802.3 LENGTH; on-wire = 14 + totallen
        //   mode == 0  DIX:    header start = base + hdrlen - 12
        //                      the firmware writes NOTHING at bytes 12-13; on-wire =
        //                      12 + totallen, so those two bytes come from the HOST and
        //                      can carry an arbitrary EtherType (0x0800, 0x0806, ...)
        //
        // This test needs NO synthetic frame and NO scratch memory. Once ENNS0 is up the
        // card is already transmitting COSMOS/XROUT traffic, so we simply watch the LANCE:
        // capture real frames with the mode word at its power-on value, flip it to zero,
        // and capture again. If the RE is right, the "bytes 12-13 == payload length"
        // relationship holds before the flip and stops holding after it.
        //
        // Observing the firmware's OWN frames is stronger evidence than injecting one:
        // nothing here is invented, so a pass cannot be an artefact of a hand-built request.
        // ================================================================================

        /// <summary>Firmware mode word: nonzero = 802.3 length validation, zero = Ethernet II / DIX.</summary>
        private const uint MODE_WORD = 0x0001888Au;

        /// <summary>One captured outgoing frame (a copy - the LANCE reuses its buffer).</summary>
        private sealed class CapturedFrame
        {
            public byte[] Bytes = Array.Empty<byte>();
            public int Length;
        }

        private readonly System.Collections.Generic.List<CapturedFrame> _captured =
            new System.Collections.Generic.List<CapturedFrame>();
        private readonly object _capLock = new object();
        private bool _capturing;

        /// <summary>Read a big-endian word straight from card DRAM (non-trapping raw path).</summary>
        private ushort DramWord(uint offset) =>
            (ushort)((_eth.DeviceRAM.ReadZ(offset) << 8) | _eth.DeviceRAM.ReadZ(offset + 1));

        /// <summary>Write a big-endian word straight into card DRAM.</summary>
        private void WriteDramWord(uint offset, ushort value)
        {
            _eth.DeviceRAM.WriteZ(offset, (byte)(value >> 8));
            _eth.DeviceRAM.WriteZ(offset + 1, (byte)(value & 0xFF));
        }

        /// <summary>Start collecting frames the LANCE transmits. Copies each buffer immediately.</summary>
        private void StartCapture()
        {
            lock (_capLock) { _captured.Clear(); _capturing = true; }
        }

        /// <summary>Stop collecting and return what was seen since StartCapture.</summary>
        private CapturedFrame[] StopCapture()
        {
            lock (_capLock)
            {
                _capturing = false;
                var result = new CapturedFrame[_captured.Count];
                for (int i = 0; i < _captured.Count; i++) result[i] = _captured[i];
                _captured.Clear();
                return result;
            }
        }

        private void OnLanceTransmit(byte[] data, int length)
        {
            lock (_capLock)
            {
                if (!_capturing) return;
                if (length <= 0 || data == null) return;
                var copy = new byte[length];
                for (int i = 0; i < length; i++) copy[i] = data[i];
                _captured.Add(new CapturedFrame { Bytes = copy, Length = length });
            }
        }

        /// <summary>
        /// Count how many captured frames satisfy the 802.3 relationship
        /// "bytes 12-13 == on-wire length - 14", i.e. the firmware wrote the payload length
        /// into the type/length field. Frames padded to the 60-byte minimum are skipped: the
        /// pad changes the on-wire length without changing the length field, so they carry no
        /// information either way (padding is active because g_maOperatingMode == 4).
        /// </summary>
        private static void ClassifyFrames(CapturedFrame[] frames, out int lengthLike, out int typeLike, out int skipped)
        {
            lengthLike = 0; typeLike = 0; skipped = 0;
            for (int i = 0; i < frames.Length; i++)
            {
                CapturedFrame f = frames[i];
                if (f.Length < 15) { skipped++; continue; }
                if (f.Length <= 60) { skipped++; continue; }   // minimum-frame pad hides the relationship
                int field = (f.Bytes[12] << 8) | f.Bytes[13];
                if (field == f.Length - 14) lengthLike++;
                else typeLike++;
            }
        }

        private static string Describe(CapturedFrame[] frames, int max)
        {
            var sb = new StringBuilder();
            int n = frames.Length < max ? frames.Length : max;
            for (int i = 0; i < n; i++)
            {
                CapturedFrame f = frames[i];
                int field = f.Length >= 14 ? ((f.Bytes[12] << 8) | f.Bytes[13]) : -1;
                sb.Append($"    len={f.Length,4}  bytes12-13=0x{field:X4}  len-14={f.Length - 14}");
                sb.AppendLine(field == f.Length - 14 ? "   <- 802.3 length" : "   <- NOT a length");
            }
            return sb.ToString();
        }

        /// <summary>
        /// GROUND-TRUTH capture: run the user's exact LAN recipe (start-net-server,,,N, NO rt-enns0)
        /// against the REAL 68K oracle card, so we can see how the real card handles the LAN path -
        /// specifically whether it reaches "ENNS0 started" and what its port-6 receive / burst-2
        /// conversation looks like. The HLE replays a WAN capture and hangs on LAN; this records the
        /// real LAN sequence to compare against. Explicit so it only runs when asked (one boot, ~4 min).
        /// The decisive span is written to the ORACLE device log by ArmDeviceLog (see OnDeviceLog).
        /// </summary>
        [Test, Explicit("Ground-truth: real 68K card on the LAN (,,,N) path. One boot ~4 min.")]
        public void Boot_EnnS0_Lan_CaptureOracleBurst2()
        {
            bool started = BootLoginAndStartEnns0(takePreSnapshot: false, wan: false, useRtEnns0: false);
            TestContext.Progress.WriteLine($"ORACLE LAN (,,,N, no rt-enns0): ENNS0 started = {started}");
            TestContext.Out.WriteLine(started
                ? "ORACLE reached 'ENNS0 started' on the LAN path - burst-2 captured in the device log."
                : "ORACLE did NOT reach 'ENNS0 started' on the LAN path - the real card behaves the same as HLE here.");
            // Report only: this is a diagnostic capture, not a pass/fail gate. We inspect the device log
            // afterwards to learn the real card's port-6 receive sequence. Do not assert 'started'.
        }

        /// <summary>
        /// GROUND-TRUTH for the HLE reactive-transmit work: boot the LAN recipe on the REAL 68K card,
        /// then `conn-to d102` and capture the EXACT Ethernet frames the firmware puts on the wire via
        /// the LANCE. The HLE must reproduce these. Dumps full hex of the first frames so we can decode
        /// the XMSG-over-Ethernet connect encapsulation the card emits. Explicit (one boot ~4-5 min).
        /// </summary>
        [Test, Explicit("Ground-truth: real 68K card conn-to d102 TX frames on LAN. One boot ~4-5 min.")]
        public void ConnectTo_D102_Lan_CaptureOracleTxFrames()
        {
            bool started = BootLoginAndStartEnns0(takePreSnapshot: false, wan: false, useRtEnns0: false);
            TestContext.Progress.WriteLine($"ORACLE LAN start-net-server: started={started}");
            Assert.That(started, Is.True, "start-net-server,enns0,,,N must reach 'ENNS0 started' before conn-to");

            // Byte-exact on-wire view of what the real card transmits for a conn-to.
            _eth.MemoryMap.Lance.OnPacketTransmit += OnLanceTransmit;
            try
            {
                // Define the network connection for D102 over ENNS0, leave X-C, then connect. Capture ONLY
                // the conn-to span so the frames we record are the connect traffic, not earlier chatter.
                // Arm the device log across DEF-NETWORK-CONN + conn-to so we also capture the real card's
                // PIL=12 XMSG sequence for these commands - that is what the HLE reactive card must replay.
                ArmDeviceLog();
                Cmd("DEF-NETWORK-CONN D102 ENNS0,,0,0,0,0", 6_000);
                Cmd("exit", 4_000);   // back to the SINTRAN '@' prompt for conn-to
                StartCapture();
                Cmd("conn-to d102", 30_000);
                CapturedFrame[] frames = StopCapture();
                DisarmDeviceLog();

                TestContext.Out.WriteLine($"conn-to d102 (ORACLE): captured {frames.Length} TX frame(s).");
                TestContext.Out.WriteLine(Describe(frames, 16));
                // Full hex of the first few frames so the HLE transmit path can be built to match them.
                int show = frames.Length < 6 ? frames.Length : 6;
                for (int i = 0; i < show; i++)
                {
                    CapturedFrame f = frames[i];
                    var sb = new StringBuilder();
                    sb.Append($"  frame[{i}] len={f.Length}: ");
                    for (int b = 0; b < f.Length; b++) sb.Append($"{f.Bytes[b]:X2} ");
                    TestContext.Out.WriteLine(sb.ToString());
                }
                // Report-only ground-truth capture: assert we saw at least one frame so a silent
                // "card transmitted nothing" surfaces as a red, not a green.
                Assert.That(frames.Length, Is.GreaterThan(0),
                    "the real card should transmit at least one Ethernet frame for conn-to d102");
            }
            finally
            {
                _eth.MemoryMap.Lance.OnPacketTransmit -= OnLanceTransmit;
            }
        }

        [Test]
        public void ModeWord_GatesEthernetII_OnLiveCardTraffic()
        {
            bool started = BootLoginAndStartEnns0(takePreSnapshot: false);
            TestContext.Progress.WriteLine($"ENNS0 started = {started}");

            // Subscribe to the LANCE's transmit hook - this is the byte-exact on-wire view.
            _eth.MemoryMap.Lance.OnPacketTransmit += OnLanceTransmit;
            try
            {
                ushort modeAtRest = DramWord(MODE_WORD);
                TestContext.Progress.WriteLine($"mode word 0x1888A at rest = 0x{modeAtRest:X4} " +
                                          $"({(modeAtRest != 0 ? "802.3" : "DIX")})");
                Assert.That(modeAtRest, Is.Not.EqualTo(0),
                    "expected the card to come up in 802.3 mode (nonzero); the DIX experiment needs that starting point");

                // ---- Phase A: capture the firmware's own frames in 802.3 mode ----
                StartCapture();
                RunFor(20_000);
                CapturedFrame[] before = StopCapture();
                ClassifyFrames(before, out int beforeLen, out int beforeType, out int beforeSkipped);
                TestContext.Progress.WriteLine($"PHASE A (mode=0x{modeAtRest:X4}): {before.Length} frames, " +
                                          $"{beforeLen} length-like, {beforeType} type-like, {beforeSkipped} skipped");
                TestContext.Progress.WriteLine(Describe(before, 10));

                if (before.Length == 0)
                    Assert.Inconclusive("the card transmitted nothing in phase A - no traffic to classify, " +
                                        "so the flip cannot be evaluated (this is not a failure of the model)");

                // ---- Flip the mode word to DIX ----
                WriteDramWord(MODE_WORD, 0);
                Assert.That(DramWord(MODE_WORD), Is.EqualTo(0), "mode word did not take the written value");
                TestContext.Progress.WriteLine("mode word 0x1888A set to 0 (DIX)");

                // ---- Phase B: capture again ----
                StartCapture();
                RunFor(20_000);
                CapturedFrame[] after = StopCapture();
                ClassifyFrames(after, out int afterLen, out int afterType, out int afterSkipped);
                TestContext.Progress.WriteLine($"PHASE B (mode=0x0000): {after.Length} frames, " +
                                          $"{afterLen} length-like, {afterType} type-like, {afterSkipped} skipped");
                TestContext.Progress.WriteLine(Describe(after, 10));

                if (after.Length == 0)
                    Assert.Inconclusive("the card transmitted nothing after the flip - cannot distinguish " +
                                        "'DIX changed the header' from 'traffic simply stopped'");

                // The claim under test: in 802.3 mode the firmware writes the payload length into
                // bytes 12-13, so unpadded frames satisfy field == len-14. Clearing the mode word
                // must stop that happening.
                Assert.That(beforeLen, Is.GreaterThan(0),
                    "phase A produced no frame whose bytes 12-13 equal (length - 14); the 802.3 " +
                    "half of the model is not visible in this traffic, so the flip proves nothing");

                Assert.That(afterLen, Is.EqualTo(0),
                    $"after clearing the mode word {afterLen} frame(s) still carried a valid 802.3 " +
                    "length in bytes 12-13 - the firmware is still building a 14-byte header, which " +
                    "contradicts the XMTRINGAPPEND decode");
            }
            finally
            {
                _eth.MemoryMap.Lance.OnPacketTransmit -= OnLanceTransmit;
            }
        }

        // ================================================================================
        // DIX TRANSMIT INJECTION
        //
        // Measured 2026-07-28: once ENNS0 reports started the card transmits NOTHING on its
        // own (0 frames in 20 s - see ModeWord_GatesEthernetII_OnLiveCardTraffic). So there
        // is no live traffic to watch, and a frame has to be handed to the firmware.
        //
        // We do that the way the firmware's OWN producer does it (68K 0xB444-0xB456):
        // build a request node, put its address in the data-queue pending head 0x1A2BC, and
        // let the deferred-send flusher pick it up. That routes through POSI_SEND (0x8AC8)
        // -> the message layer -> DATASERVIC (0x6ACA) -> validation -> XMTRINGAPPEND
        // (0x6054) -> the LANCE. Nothing here is a synthetic entry point.
        //
        // Node and descriptor layout are from the plate comments at 68K 0x6054 / 0x8AC8:
        //   node +0x00 long  next link (0)
        //        +0x04 word  id - MUST equal the live value in 0x188C8, else status -17
        //        +0x0A byte  subfunction << 2; 0x40 = transmit (index 16)
        //        +0x14 long  version, MUST be 1, else -21
        //        +0x18       transmit descriptor:
        //              +0x00 long  buffer base address (68K address == card DRAM offset)
        //              +0x06 word  hdrlen  (descriptor +0x06 == node +0x1E)
        //              +0x08 word  totallen (descriptor +0x08 == node +0x20), <= 1500
        //        +0x22 6 by  destination MAC
        //
        // With the mode word clear the firmware builds the header BACKWARDS from
        // base + hdrlen - 12 and writes nothing at frame bytes 12-13, so those two bytes are
        // the FIRST two bytes of the host's data - which is where we put the EtherType.
        // ================================================================================

        private const uint SCRATCH_NODE = 0x00070000u;  // request node
        private const uint SCRATCH_BUF  = 0x00070100u;  // frame buffer base
        private const uint SCRATCH_LEN  = 0x00000400u;  // region we claim and first prove idle

        private const uint ID_CELL      = 0x000188C8u;  // expected id, checked by DATASERVIC
        private const uint PENDING_HEAD = 0x0001A2BCu;  // data-queue pending head, drained by the flusher
        private const uint STATION_MAC  = 0x0001885Eu;  // LNMAPHYSIC - stamped as the source address

        // ---- direct POSI_SEND invocation ----
        //
        // MEASURED: planting a node in 0x1A2BC does nothing (nothing polls it), and the card
        // transmits nothing on its own. The only remaining way to drive a transmit from a test is
        // to call the firmware's own enqueue primitive, POSI_SEND (0x8AC8), the way its producer
        // does at 0xB444-0xB456.
        //
        // PLANC calling convention, read from the prologue at 0x8AC8:
        //     2f 0e        move.l  A6,-(SP)      save the caller frame
        //     2c 56        movea.l (A6),A6       A6 = *(A6) - the CALLEE frame the caller staged
        //     2d 4f 00 08  move.l  SP,(0x8,A6)
        //     2d 48 00 18  move.l  A0,(0x18,A6)  the node parameter comes in via A0
        //   and the queue object is read from (0x14, callee frame), written by the caller.
        //
        // The epilogue is  movea.l (SP)+,A6 ; movea.l (SP)+,A2 ; jmp (2,A2)  - it pops the saved
        // A6, pops the return link into A2, and jumps to link+2 (the PLANC skip return). So we
        // pre-push a fake link and let it "return" to a parked address holding an infinite loop.
        // Parking rather than single-stepping means we do not have to catch the exact instant the
        // call returns - the CPU simply spins somewhere harmless until we notice and restore it.
        private const uint POSI_SEND_ADDR = 0x00008AC8u;
        private const uint DATA_QUEUE_OBJ = 0x00018848u;
        private const uint FRAME_HOLDER   = 0x00070200u;  // A6 points here; holds -> CALLEE_FRAME
        private const uint CALLEE_FRAME   = 0x00070240u;  // the frame POSI_SEND will adopt
        private const uint PARK_ADDR      = 0x00070300u;  // fake return link; spin loop lives here
        private const uint FAKE_STACK     = 0x0007037Cu;  // SP, pointing at the pushed link

        /// <summary>
        /// Call POSI_SEND(queue = data queue, node) on the live 68K and return true if it came back
        /// to the parked address. Every register is saved and restored: if this is wrong the card
        /// dies, and a dead card must not be mistaken for "DIX does not work" - the caller checks
        /// the card is still alive afterwards.
        /// </summary>
        private bool CallPosiSend(uint node, int timeoutMs)
        {
            var r = _eth.CPU.regs;

            // ---- save the entire visible CPU state ----
            var savedA = new uint[8];
            var savedD = new uint[8];
            for (int i = 0; i < 8; i++) { savedA[i] = r.ReadA(i); savedD[i] = r.ReadD(i); }
            uint savedPc = r.PC;
            ushort savedSr = r.StatusRegister.GetSR();

            // ---- park: 0x60FE is "bra.s *" - branch to self, an infinite loop that touches
            //      nothing. Placed at both the link and link+2 so BOTH the normal skip return
            //      (link+2) and an error return land somewhere harmless.
            WriteDramWord(PARK_ADDR, 0x60FE);
            WriteDramWord(PARK_ADDR + 2, 0x60FE);

            // ---- stage the PLANC frames ----
            WriteDramLong(FRAME_HOLDER, CALLEE_FRAME);              // *(A6) = callee frame
            WriteDramLong(CALLEE_FRAME + 0x14, DATA_QUEUE_OBJ);     // the queue object argument
            WriteDramLong(FAKE_STACK, PARK_ADDR);                   // the return link on the stack

            r.WriteA(6, FRAME_HOLDER);      // A6 = caller frame
            r.WriteA(0, node);              // A0 = the node parameter
            r.WriteA(7, FAKE_STACK);        // SP -> pushed return link
            r.WriteA(5, PARK_ADDR);         // A5 = PLANC error vector; park errors too
            r.PC = POSI_SEND_ADDR;

            // ---- let the machine run until the CPU is spinning at the park ----
            bool parked = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump();
                uint pc = _eth.CPU.regs.PC;
                if (pc == PARK_ADDR || pc == PARK_ADDR + 2) { parked = true; break; }
                Thread.Yield();
            }

            // ---- restore, whether or not it parked ----
            for (int i = 0; i < 8; i++) { r.WriteD(i, savedD[i]); r.WriteA(i, savedA[i]); }
            r.PC = savedPc;
            r.StatusRegister.SetSR(savedSr, triggerIRQ: false);
            return parked;
        }

        private void WriteDramByte(uint offset, byte value) => _eth.DeviceRAM.WriteZ(offset, value);

        private void WriteDramLong(uint offset, uint value)
        {
            _eth.DeviceRAM.WriteZ(offset, (byte)(value >> 24));
            _eth.DeviceRAM.WriteZ(offset + 1, (byte)(value >> 16));
            _eth.DeviceRAM.WriteZ(offset + 2, (byte)(value >> 8));
            _eth.DeviceRAM.WriteZ(offset + 3, (byte)value);
        }

        private uint DramLong(uint offset) =>
            (uint)((_eth.DeviceRAM.ReadZ(offset) << 24) | (_eth.DeviceRAM.ReadZ(offset + 1) << 16) |
                   (_eth.DeviceRAM.ReadZ(offset + 2) << 8) | _eth.DeviceRAM.ReadZ(offset + 3));

        /// <summary>
        /// Prove the candidate scratch region is not in use before we claim it. Reading as zero
        /// is NOT evidence of being free - 0x10000 reads as plausible-looking data and turned out
        /// to be live PLANC code. So instead: snapshot it, let the machine run, and require that
        /// the firmware did not touch a single byte.
        /// </summary>
        private bool ScratchRegionIsIdle(int settleMs)
        {
            var before = new byte[SCRATCH_LEN];
            for (uint i = 0; i < SCRATCH_LEN; i++) before[i] = _eth.DeviceRAM.ReadZ(SCRATCH_NODE + i);
            RunFor(settleMs);
            for (uint i = 0; i < SCRATCH_LEN; i++)
                if (_eth.DeviceRAM.ReadZ(SCRATCH_NODE + i) != before[i]) return false;
            return true;
        }

        /// <summary>
        /// Build a transmit request in the verified-idle scratch region, hand it to the firmware via
        /// POSI_SEND, and return whatever the LANCE emitted. Shared by the DIX and 802.3 tests so the
        /// node/descriptor construction exists in exactly one place.
        ///
        /// dix == true  -> mode word 0x1888A cleared; hdrlen 12; the caller's first two payload bytes
        ///                 become frame bytes 12-13 (the EtherType).
        /// dix == false -> mode word left at its power-on value; hdrlen 14; the firmware is expected
        ///                 to write the payload length into bytes 12-13 itself.
        /// </summary>
        private CapturedFrame[] SendFrameThroughFirmware(bool dix, byte[] payload, byte[] dstMac,
                                                         out byte[] srcMac, out ushort hdrLen, out ushort totalLen)
        {
            if (!ScratchRegionIsIdle(5_000))
                Assert.Inconclusive($"candidate scratch at 0x{SCRATCH_NODE:X5} was modified by the firmware " +
                                    "while the machine ran - it is NOT free, pick another region rather than " +
                                    "corrupting live state");
            TestContext.Progress.WriteLine($"scratch 0x{SCRATCH_NODE:X5}+0x{SCRATCH_LEN:X} verified idle");

            // Preconditions DATASERVIC checks before it will look at the descriptor at all.
            ushort id = DramWord(ID_CELL);
            ushort dataPathUp = DramWord(0x000188C6u);
            TestContext.Progress.WriteLine($"id(0x188C8)=0x{id:X4}  dataPath(0x188C6)=0x{dataPathUp:X4}");
            Assert.That(dataPathUp, Is.Not.EqualTo(0), "data path is down (0x188C6 == 0) - transmit would return -16");

            if (dix)
            {
                WriteDramWord(MODE_WORD, 0);
                Assert.That(DramWord(MODE_WORD), Is.EqualTo(0), "mode word did not take the written value");
            }
            TestContext.Progress.WriteLine($"mode word 0x1888A = 0x{DramWord(MODE_WORD):X4} ({(dix ? "DIX" : "802.3")})");

            hdrLen = (ushort)(dix ? 12 : 14);
            totalLen = (ushort)payload.Length;

            for (int i = 0; i < payload.Length; i++)
                WriteDramByte((uint)(SCRATCH_BUF + hdrLen + i), payload[i]);

            WriteDramLong(SCRATCH_NODE + 0x00, 0);           // next link
            WriteDramWord(SCRATCH_NODE + 0x04, id);          // id must match 0x188C8
            WriteDramByte(SCRATCH_NODE + 0x0A, 0x40);        // subfunction 16 << 2 = transmit
            WriteDramLong(SCRATCH_NODE + 0x14, 1);           // version
            WriteDramLong(SCRATCH_NODE + 0x18, SCRATCH_BUF); // descriptor +0x00 buffer base
            WriteDramWord(SCRATCH_NODE + 0x1E, hdrLen);      // descriptor +0x06 hdrlen
            WriteDramWord(SCRATCH_NODE + 0x20, totalLen);    // descriptor +0x08 totallen
            for (int i = 0; i < 6; i++)
                WriteDramByte((uint)(SCRATCH_NODE + 0x22 + i), dstMac[i]);

            srcMac = new byte[6];
            for (int i = 0; i < 6; i++) srcMac[i] = _eth.DeviceRAM.ReadZ((uint)(STATION_MAC + i));
            TestContext.Progress.WriteLine(
                $"station MAC = {srcMac[0]:X2}:{srcMac[1]:X2}:{srcMac[2]:X2}:{srcMac[3]:X2}:{srcMac[4]:X2}:{srcMac[5]:X2}");

            _eth.MemoryMap.Lance.OnPacketTransmit += OnLanceTransmit;
            try
            {
                StartCapture();

                // MEASURED 2026-07-28: planting the node in the pending head 0x1A2BC does NOTHING -
                // it was still there after 20 s and after three GPIP I6 doorbell strobes. Nothing on
                // an idle card polls that cell; the producer writes it and drains it inside the same
                // call path. So call the firmware's enqueue primitive directly.
                bool parked = CallPosiSend(SCRATCH_NODE, 20_000);
                TestContext.Progress.WriteLine($"POSI_SEND returned to park = {parked}");

                RunFor(15_000);
                CapturedFrame[] frames = StopCapture();
                bool alive = _eth.Is68KRunning;
                TestContext.Progress.WriteLine($"frames={frames.Length}  cardAlive={alive}");
                TestContext.Progress.WriteLine(Describe(frames, 5));

                // A broken hijack must never masquerade as a firmware behaviour result.
                if (!parked)
                    Assert.Inconclusive("POSI_SEND never returned to the parked address - the call " +
                                        "setup is wrong (frame staging or stack), so nothing can be " +
                                        "concluded about the transmit path");
                if (!alive)
                    Assert.Inconclusive("the 68K stopped running after the hijack - register restore " +
                                        "was incomplete; the result says nothing about the mode word");

                if (frames.Length == 0)
                {
                    // NOTE: do NOT report a "node status" from node+0x26. DATASERVIC writes its
                    // status to (0x26,A6) where A6 is the PLANC FRAME, not the node - the node is at
                    // (0x18,A6). node+0x26 holds the destination MAC bytes we wrote at node+0x22.
                    Assert.Inconclusive("POSI_SEND completed and the card is alive, but no frame " +
                                        "reached the LANCE - the node was accepted by the queue and " +
                                        "then rejected downstream, so the DESCRIPTOR contents are wrong " +
                                        "rather than the delivery mechanism");
                }
                return frames;
            }
            finally
            {
                _eth.MemoryMap.Lance.OnPacketTransmit -= OnLanceTransmit;
            }
        }

        /// <summary>Common header checks: destination MAC as supplied, source MAC from LNMAPHYSIC.</summary>
        private static void AssertMacHeader(CapturedFrame f, byte[] dstMac, byte[] srcMac)
        {
            Assert.That(f.Length, Is.GreaterThanOrEqualTo(14), "frame too short to contain a MAC header");
            for (int i = 0; i < 6; i++)
                Assert.That(f.Bytes[i], Is.EqualTo(dstMac[i]), $"destination MAC byte {i} mismatch");
            for (int i = 0; i < 6; i++)
                Assert.That(f.Bytes[6 + i], Is.EqualTo(srcMac[i]), $"source MAC byte {i} mismatch");
        }

        /// <summary>A recognisable payload we can check survived DMA byte for byte.</summary>
        private static byte[] MakeBody(int len)
        {
            var b = new byte[len];
            for (int i = 0; i < len; i++) b[i] = (byte)(0xA0 + (i & 0x0F));
            return b;
        }

        private static readonly byte[] TestDstMac = new byte[] { 0x08, 0x00, 0x26, 0x00, 0x00, 0x99 };

        [Test]
        public void Transmit_DixFrame_IsEmittedByTheLance()
        {
            TestContext.Progress.WriteLine($"ENNS0 started = {BootLoginAndStartEnns0(takePreSnapshot: false)}");

            // In DIX mode the host supplies bytes 12-13, so the payload starts with the EtherType.
            byte[] body = MakeBody(40);
            var payload = new byte[2 + body.Length];
            payload[0] = 0x08; payload[1] = 0x00;                       // EtherType 0x0800 (IPv4)
            for (int i = 0; i < body.Length; i++) payload[2 + i] = body[i];

            CapturedFrame[] frames = SendFrameThroughFirmware(
                dix: true, payload, TestDstMac, out byte[] srcMac, out ushort hdrLen, out ushort totalLen);

            CapturedFrame f = frames[0];
            AssertMacHeader(f, TestDstMac, srcMac);

            // THE CLAIM: with the mode word clear the firmware writes nothing at bytes 12-13, so our
            // EtherType survives instead of being overwritten by a payload length.
            int field = (f.Bytes[12] << 8) | f.Bytes[13];
            Assert.That(field, Is.EqualTo(0x0800),
                $"bytes 12-13 are 0x{field:X4}, not the EtherType 0x0800 we supplied. " +
                $"If they equal {f.Length - 14} the firmware still wrote an 802.3 length, " +
                "which would contradict the XMTRINGAPPEND decode.");

            for (int i = 0; i < body.Length && 14 + i < f.Length; i++)
                Assert.That(f.Bytes[14 + i], Is.EqualTo(body[i]), $"payload byte {i} mismatch");
        }

        // ================================================================================
        // TWO-CONTROLLER MAC EXPERIMENT
        //
        // The card has NO address PROM - the station MAC at LNMAPHYSIC (0x1885E) is written by
        // the host with command 0. So the MAC is whatever SINTRAN writes, and with two cards the
        // question is whether SINTRAN holds a per-card address or gives both the same one.
        //
        // This cannot be answered by reading code: no two-card machine has ever been built here.
        // It has to be run. If both cards end up with the SAME MAC, receive filtering breaks on
        // both and dual-card operation needs host-side work - which matters because 0x1888A is
        // global, so running COSMOS on one card and TCP/IP on the other is currently the only way
        // to have both at once.
        //
        // Run with:  RETROCORE_ETH_CARDS=2  (and alone - one boot per process, see above)
        // ================================================================================
        [Test]
        public void TwoControllers_StationMacAssignment()
        {
            if (_eth2 == null)
                Assert.Ignore("second controller not configured - set RETROCORE_ETH_CARDS=2 to run this");

            TestContext.Progress.WriteLine($"ENNS0 started = {BootLoginAndStartEnns0(takePreSnapshot: false)}");

            var mac0 = new byte[6];
            var mac1 = new byte[6];
            for (int i = 0; i < 6; i++)
            {
                mac0[i] = _eth.DeviceRAM.ReadZ((uint)(STATION_MAC + i));
                mac1[i] = _eth2!.DeviceRAM.ReadZ((uint)(STATION_MAC + i));
            }

            string s0 = $"{mac0[0]:X2}:{mac0[1]:X2}:{mac0[2]:X2}:{mac0[3]:X2}:{mac0[4]:X2}:{mac0[5]:X2}";
            string s1 = $"{mac1[0]:X2}:{mac1[1]:X2}:{mac1[2]:X2}:{mac1[3]:X2}:{mac1[4]:X2}:{mac1[5]:X2}";
            TestContext.Progress.WriteLine($"card 0 (thumbwheel 0) LNMAPHYSIC = {s0}  68KRunning={_eth.Is68KRunning}");
            TestContext.Progress.WriteLine($"card 1 (thumbwheel 1) LNMAPHYSIC = {s1}  68KRunning={_eth2!.Is68KRunning}");

            bool card1Programmed = false;
            for (int i = 0; i < 6; i++) if (mac1[i] != 0) { card1Programmed = true; break; }

            // The deliverable is the OBSERVATION, so record it plainly rather than asserting a
            // preferred outcome. Only a genuinely useless run (card 0 never programmed) fails.
            bool card0Programmed = false;
            for (int i = 0; i < 6; i++) if (mac0[i] != 0) { card0Programmed = true; break; }
            Assert.That(card0Programmed, Is.True,
                "card 0 has no station MAC at all - SINTRAN did not complete bring-up, so the " +
                "two-card comparison says nothing");

            if (!card1Programmed)
                TestContext.Progress.WriteLine(
                    "RESULT: SINTRAN programmed only card 0. The second controller was never given " +
                    "a station address, so it is not being initialised as a second network interface.");
            else if (s0 == s1)
                TestContext.Progress.WriteLine(
                    "RESULT: BOTH cards carry the SAME MAC - SINTRAN has no per-card address. " +
                    "Receive filtering would break on both; dual-card operation needs host-side work.");
            else
                TestContext.Progress.WriteLine(
                    "RESULT: the two cards carry DISTINCT MACs - SINTRAN does assign per-card " +
                    "addresses, so COSMOS on one card and TCP/IP on the other is viable.");
        }

        [Test]
        public void Transmit_8023Frame_FirmwareWritesTheLengthField()
        {
            TestContext.Progress.WriteLine($"ENNS0 started = {BootLoginAndStartEnns0(takePreSnapshot: false)}");

            // The other half of the A/B pair. Mode word left at its power-on value (802.3), hdrlen 14,
            // and the payload is pure body - the firmware is expected to write the length into bytes
            // 12-13 itself. Body deliberately long enough that the on-wire frame exceeds the 60-byte
            // minimum pad, otherwise the pad hides the relationship being tested.
            byte[] body = MakeBody(64);

            CapturedFrame[] frames = SendFrameThroughFirmware(
                dix: false, body, TestDstMac, out byte[] srcMac, out ushort hdrLen, out ushort totalLen);

            CapturedFrame f = frames[0];
            AssertMacHeader(f, TestDstMac, srcMac);

            // THE MIRROR CLAIM: in 802.3 mode the firmware writes descriptor.totallen at bytes 12-13.
            int field = (f.Bytes[12] << 8) | f.Bytes[13];
            Assert.That(field, Is.EqualTo((int)totalLen),
                $"bytes 12-13 are 0x{field:X4} but descriptor.totallen was {totalLen}. In 802.3 mode " +
                "XMTRINGAPPEND is supposed to write the payload length into the type/length field.");

            // And the on-wire length should be 14 + totallen (before any minimum-frame padding).
            Assert.That(f.Length, Is.EqualTo(14 + totalLen),
                $"on-wire length {f.Length} != 14 + totallen ({14 + totalLen}) - the 802.3 header is " +
                "not the 14 bytes the decode predicts");

            for (int i = 0; i < body.Length && 14 + i < f.Length; i++)
                Assert.That(f.Bytes[14 + i], Is.EqualTo(body[i]), $"payload byte {i} mismatch");
        }
    }
}
