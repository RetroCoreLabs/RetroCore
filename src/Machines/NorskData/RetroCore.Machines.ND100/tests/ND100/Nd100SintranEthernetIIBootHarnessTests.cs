//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100SintranEthernetIIBootHarnessTests.cs
// PURPOSE: Full-system AUTOMATED SINTRAN III boot -> login -> XMSG start ->
//          Ethernet network server, with the ND Ethernet II controller
//          (ND-110063 / PCB 3094) instrumented so every Device-level log line
//          it emits during the XMSG / ENNS0 bring-up is captured to a file for
//          off-line analysis.
//
//   Reproduces the interactive ND100-ETH boot from the CLI script exactly:
//       RetroCore\scripts\ND100\ND100-configs.ini  label ND100-ETH:
//         cpu config --cpu=ND100CX --mms=MMS2 --fpp=FPP48 --memory=4096
//         device add FX 0 / SMD 0 / TERM 5 / TERM 6 / ETH 0 / HDLC 1
//       RetroCore\INI\ND100Script.ini  label ND-BOOT-ETHII-SINTRAN:
//         attach bd0 BIGDISK0-L.IMG
//         boot bd0
//   NOTE the 4 MB RAM: XMSG fails to RT-load with the old 512 KB config
//   ("XMSG startup error: Not loaded correctly with RT loader"), so this
//   harness MUST use 4096 KB to match the working boot.
//
//   Operator dialogue (driven exactly as a human does it, per Ronny 2026-07-23):
//       - wait for the banner line "SINTRAN III RUNNING"
//       - ~1 s settle, then ESC (0x1B) wakes the login prompt
//       - "ENTER "     -> type user "system"
//       - "PASSWORD:"  -> empty (just CR, no password on this image)
//       - "@" command prompt reached
//       -- from here the XMSG + Ethernet-server bring-up sequence Ronny uses --
//       - "sin"                        (enter the SINTRAN service program)
//       - "start-x"                    (start XMSG)
//       - "exit"                       (leave the service program)
//       - "rt enns0"                   (RT-load the Ethernet network server)
//       - "x"
//       - "START-NETWORK-SERVER ENNS0" (bring the Ethernet server up -> XROUT)
//
//   WHY: the live failure is XROUT registration ("Error in communicating with
//   XROUT ... Unknown name") and, before the 4 MB fix, an XMSG RT-loader error.
//   Ronny's standing directive is that the bug is in the C# Ethernet controller
//   (NDBusEthernetII), NOT in XROUT/XMSG. This harness makes the whole sequence
//   reproducible headless and captures the controller's Device log across the
//   XMSG-start / RT-ENNS0 / START-NETWORK-SERVER window so the controller-side
//   behaviour can be analysed off a fixed run instead of by hand.
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test Emulated.Tests --filter "FullyQualifiedName~Nd100SintranEthernetIIBootHarnessTests"
//
// The BIGDISK0-L image is NOT a committed git asset. It is READ (never written -
// AttachDeviceFile mounts from an in-memory copy, so the file on disk is left
// untouched). If the image is absent/locked the test is Ignored (never a red
// failure on CI).
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine; // MachineEnvironment
using RetroCore.Buses.NDBus.Network; // LanceHostLink (live host-NIC bridge through the shared host path)
using RetroCore.Buses.NDBus;   // NDBusEthernetII, NDBusDeviceBase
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
    [Explicit("Long-running full-system boot: boots SINTRAN III L from BIGDISK0-L and drives XMSG + the Ethernet II network server")]
    public class Nd100SintranEthernetIIBootHarnessTests
    {
        // The boot pack used by the ETHII-SINTRAN CLI label. READ-ONLY here: we mount
        // an in-memory copy, so SINTRAN's boot/login writes never reach the file.
        private static readonly string ImagePath = Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L.IMG");

        // SINTRAN K, with XMSG L03 + COSMOS Basic E04 installed and wired to start from the boot
        // batch job. Used by tests whose name ends "_OnK". It is NOT interchangeable with the L
        // pack: only K accepts COSMOS revision E, so remote FILE ACCESS (the *FA-SERVER path) can
        // only be exercised here.
        private static readonly string ImagePathK = Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0K") ?? Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-K.IMG");

        // 4 MB RAM - REQUIRED: XMSG will not RT-load under the old 512 KB config
        // ("Not loaded correctly with RT loader"). Matches ND100-ETH --memory=4096.
        private const uint MemoryKB = 4096;

        private const int BatchCycles = 2_000_000; // large, app-like batch (see WallClock pacing below)
        private const char ESC = (char)0x1B;

        // Where the captured Ethernet-controller Device log + console transcript land.
        private static readonly string ScratchDir =
            Path.Combine(Path.GetTempPath(), "retrocore-nd-ethernet");
        private static readonly string EthLogPath = Path.Combine(ScratchDir, "ethii-controller-log.txt");
        private static readonly string ConsolePath = Path.Combine(ScratchDir, "ethii-console.txt");
        // Transcript for the XROUT-registry probe test (separate so it is not overwritten
        // by the Ethernet harness run).
        private static readonly string RegistryPath = Path.Combine(ScratchDir, "xrout-registry-console.txt");
        // Transcript for the name-lookup probe (XSGMG / XSGIN hunt), likewise its own file.
        private static readonly string NameLookupPath = Path.Combine(ScratchDir, "xrout-name-lookup-console.txt");
        // Transcript for the raw XROUT request-builder discovery run.
        private static readonly string RawBuilderPath = Path.Combine(ScratchDir, "xrout-raw-builder-console.txt");
        // Transcript for the COSMOS file-transfer probe.
        private static readonly string FileTransferPath = Path.Combine(ScratchDir, "cosmos-file-transfer-console.txt");
        // Transcript for the remote file-access probe (SINTRAN K only).
        private static readonly string RemoteFileAccessPath = Path.Combine(ScratchDir, "cosmos-remote-file-access-console.txt");
        // Transcript for the file-TRANSFER probe re-run on the K image.
        private static readonly string FileTransferKPath = Path.Combine(ScratchDir, "cosmos-file-transfer-k-console.txt");

        private ND100Machine _machine = null!;
        private NDBusEthernetII _eth = null!;   // the ND Ethernet II controller under investigation

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();

        private int _bootAddress;
        private bool _pumpedOnce;

        // ── Ethernet-controller Device-log capture ──
        // The controller logs richly via Logger.Log(..., LogLevel.Device). We route the
        // Logger to its Event sink and keep ONLY Device/Machine level lines, appended to a
        // file. Capture is armed only AFTER login (boot itself would flood the log with
        // unrelated SMD/floppy/terminal Device chatter), so the file is focused on the
        // XMSG-start / RT-ENNS0 / START-NETWORK-SERVER window.
        private StreamWriter? _ethLog;
        private readonly object _ethLogLock = new object();
        private bool _ethCaptureArmed;
        private bool _noHdlc;

        [SetUp]
        public void Setup()
        {
            Directory.CreateDirectory(ScratchDir);

            // Which pack? Tests whose name ends "_OnK" boot the SINTRAN K image, everything else the
            // L image. K is a different machine, not a newer one: it accepts COSMOS revision E, so
            // remote FILE ACCESS works there and cannot work on L or M (the File User is gated at
            // revision F). Selecting by test name keeps one [SetUp] rather than duplicating the
            // whole fixture for a one-line difference.
            bool useK = TestContext.CurrentContext.Test.Name.EndsWith("_OnK", StringComparison.Ordinal);
            string image = useK ? ImagePathK : ImagePath;

            // ND_SINTRAN_IMAGE names another pack to boot instead (still read into memory, never
            // written). Used to run the START-XMSG halt check against a user's real boot pack.
            string? overrideImage = Environment.GetEnvironmentVariable("ND_SINTRAN_IMAGE");
            if (!string.IsNullOrEmpty(overrideImage)) image = overrideImage;

            // ND_SINTRAN_NO_HDLC=1 leaves the HDLC line out, to mirror an ini that has no HDLC device.
            _noHdlc = Environment.GetEnvironmentVariable("ND_SINTRAN_NO_HDLC") == "1";

            // Read the pack into memory FIRST (a locked/absent file => Ignore, never a red fail).
            byte[] data;
            try
            {
                data = File.ReadAllBytes(image);
            }
            catch (Exception ex)
            {
                Assert.Ignore($"SINTRAN pack not readable at '{image}' ({ex.GetType().Name}: {ex.Message}) - " +
                              "close the running emulator or copy the image there first. Skipping.");
                return;
            }

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // keep the long boot quiet until we arm capture

            // "ND" defaults are ND100CX / MMS2 / FPP48 / 2 MB; we only need to raise RAM to 4 MB.
            _machine = new ND100Machine(MachineEnvironment.Test);
            bool memSet = _machine.SetCpuConfigValue("memory", MemoryKB.ToString());
            Assert.That(memSet, Is.True, "failed to set 4 MB memory config");
            Assert.That(_machine.ApplyCpuConfig(), Is.True, "ApplyCpuConfig(4 MB) failed");

            // "device add FX 0 / SMD 0 / TERM 5 / TERM 6 / ETH 0 / HDLC 1" - mirrors ND100-ETH.
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("SMD", 0);   // -> controller bd0
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _eth = (NDBusEthernetII)_machine.CreateAndRegisterDevice("ETH", 0); // the controller under test
            if (!_noHdlc)
                _machine.CreateAndRegisterDevice("HDLC", 1);   // XMSG/XROUT needs an HDLC line present

            // Live host-NIC bridge: put the card's transmitted COSMOS frames onto a real
            // adapter so they can be captured in Wireshark. Opt-in via ND_PCAP_IF.
            SetupPcapBridge();

            // Console capture (device 1, auto-created by the machine).
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // Mount the in-memory copy (non-destructive to the file), then raw block-0 boot.
            bool mounted = _machine.AttachDeviceFile("BD0", image, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount BIGDISK0-L on bd0: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "SMD raw block-0 boot did not load");

            // Flip the RTC from DETERMINISTIC (Test) to WALL-CLOCK pacing, exactly as a
            // non-Test machine does - the interactive boot/login timing depends on it.
            var devs = _machine.systemBus?.GetIODevices16();
            if (devs != null)
            {
                for (int i = 0; i < devs.Count; i++)
                    if (devs[i] is NDBusRTC rtc) rtc.WallClockPacing = true;
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
            _eth?.DetachNetwork();
            DisarmEthCapture();
            // Direct dispose too (NUnit1032: the analyzer wants the StreamWriter field
            // released in [TearDown]; DisarmEthCapture already nulls it after disposing).
            _ethLog?.Dispose();
            _ethLog = null;
            // Persist the full console transcript for the record.
            try { File.WriteAllText(ConsolePath, ConsoleText()); } catch { }
        }

        // ── Ethernet Device-log capture plumbing ──

        /// <summary>Route the Logger to its Event sink at Device level and append every Device/Machine
        /// line to the Ethernet-controller log file. Called AFTER login so the file is focused on the
        /// XMSG / ENNS0 window rather than the boot's unrelated Device chatter.</summary>
        private void ArmEthCapture()
        {
            if (_ethCaptureArmed) return;
            _ethLog = new StreamWriter(EthLogPath, false) { AutoFlush = true };
            _ethLog.WriteLine($"# ND Ethernet II controller Device log - captured {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            _ethLog.WriteLine($"# machine: ND100CX / MMS2 / FPP48 / {MemoryKB} KB; image {ImagePath}");
            Logger.SetLogLevel(Logger.LogLevel.Device);          // pass Device (and higher), drop CPU/Opcode spam
            Logger.SetDestination(Logger.LogDestination.Event);  // route Log(...) to OnLogDebugMessage
            Logger.OnLogDebugMessage += OnLogMessage;
            _ethCaptureArmed = true;
            EthMark("Ethernet-controller Device-log capture ARMED");
        }

        private void DisarmEthCapture()
        {
            if (!_ethCaptureArmed) return;
            Logger.OnLogDebugMessage -= OnLogMessage;
            Logger.SetDestination(Logger.LogDestination.Disabled);
            Logger.SetLogLevel(Logger.LogLevel.Error);
            lock (_ethLogLock)
            {
                try { _ethLog?.Flush(); _ethLog?.Dispose(); } catch { }
                _ethLog = null;
            }
            _ethCaptureArmed = false;
        }

        /// <summary>Logger Event sink: keep only Device/Machine level lines (the controller logs at
        /// Device), write each to the capture file. No LINQ, no allocation beyond the format string.</summary>
        private void OnLogMessage(Logger.CoreLogMessage msg)
        {
            if ((int)msg.LogLevel < (int)Logger.LogLevel.Device) return;
            lock (_ethLogLock)
            {
                if (_ethLog == null) return;
                _ethLog.WriteLine($"[{msg.LogTimeStamp:HH:mm:ss.fff}] {msg.LogLevel}: {msg.LogMessage}");
            }
        }

        /// <summary>Write a human-readable marker line into the Ethernet log so the phases are easy to
        /// find, plus a one-line snapshot of the controller's coarse state.</summary>
        private void EthMark(string label)
        {
            lock (_ethLogLock)
            {
                if (_ethLog == null) return;
                _ethLog.WriteLine($"===== {label} =====  (68KRunning={_eth.Is68KRunning} memProbed={_eth.IsMemoryProbed})");
            }
            // DumpCommunicationBlock logs the comm-block state at Device level -> also lands in the file.
            // GUARD: a direct read of the comm block (memoryMap.ReadWord 0x440) can hit the 68K
            // memory map's OnBusError path and throw Cpu68KTrapException. That trap is only meant
            // to be caught inside the 68K's ExecuteOneClockCycle (during Clock/Run); called here on
            // the TEST thread it would escape and fail the run. Our instrumentation must never
            // perturb the emulation, so swallow it and note the fault in the log instead.
            try
            {
                _eth.DumpCommunicationBlock();
            }
            catch (Exception ex)
            {
                lock (_ethLogLock)
                    _ethLog?.WriteLine($"      (comm-block read faulted: {ex.GetType().Name} - {ex.Message})");
            }
        }

        // ── live host-NIC (pcap) bridge ──

        /// <summary>
        /// Bridge the ND card's LANCE to a REAL host adapter through the shared host path
        /// (LanceHostLink: RetroIO's pcap backend + EthernetManager), so every COSMOS Ethernet
        /// frame the card transmits goes onto the wire and is capturable in Wireshark. The adapter
        /// is selected by the ND_PCAP_IF environment variable (a number from the list printed
        /// here, a connection name or a description substring). Run once with it UNSET to see the
        /// list, pick your LAN adapter, then set ND_PCAP_IF and re-run. When unset there is no host
        /// bridge and the test still records every frame as an [ETH-TX] decode in the controller log.
        /// </summary>
        private void SetupPcapBridge()
        {
            System.Collections.Generic.IReadOnlyList<string> ifaces = LanceHostLink.ListAdapters();
            TestContext.Out.WriteLine("[pcap] available host interfaces (set ND_PCAP_IF to a number or a name substring):");
            for (int i = 0; i < ifaces.Count; i++)
                TestContext.Out.WriteLine("  " + i + ": " + ifaces[i]);

            string? sel = Environment.GetEnvironmentVariable("ND_PCAP_IF");
            if (string.IsNullOrWhiteSpace(sel))
            {
                TestContext.Out.WriteLine("[pcap] ND_PCAP_IF not set - no host bridge; [ETH-TX] log still records transmitted frames.");
                return;
            }

            // Use the SAME production wiring the interactive emulator uses for
            // 'device add ETH 0 --net=pcap:<iface>'.
            bool ok = _eth.AttachNetwork("pcap:" + sel.Trim(), out string message);
            TestContext.Out.WriteLine("[pcap] " + (ok ? "bridge active: " : "no host bridge: ") + message);
        }

        // ── console plumbing ──

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock) _console.Append(c);
        }

        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }
        private int ConsoleLength() { lock (_consoleLock) return _console.Length; }

        // ── machine driver ──

        /// <summary>One batch of CPU execution. First batch starts at the boot address; the
        /// rest continue from the live PC (pc=0 = "continue").</summary>
        private void Pump()
        {
            uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
            _pumpedOnce = true;
            _machine.Run(pc, BatchCycles);
        }

        /// <summary>Pump until the whole captured console contains <paramref name="marker"/>.</summary>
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
                Thread.Yield();
            }
            return -1;
        }

        /// <summary>Keep the machine running for a wall-clock settle window (no marker).</summary>
        private void RunFor(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Pump();
                Thread.Yield();
            }
        }

        /// <summary>Inject text into the active console, optionally followed by CR.</summary>
        private void Type(string text, bool enter = true)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter) _machine.SerialDataOutput('\r');
        }

        /// <summary>Type one command, mark the Ethernet log with its name, then run a settle window
        /// (the follow-on prompts for "sin"/"start-x" etc. are not all known, so we capture by time
        /// rather than assert on an unknown marker). Echoes the produced console output to the log.</summary>
        private void CmdAndCapture(string cmd, int settleMs)
        {
            int at = ConsoleLength();
            EthMark($"--> command: '{cmd}'");
            Type(cmd);
            RunFor(settleMs);
            string tail = ConsoleText();
            string produced = tail.Length > at ? tail.Substring(at) : "(no output)";
            lock (_ethLogLock) _ethLog?.WriteLine($"----- console after '{cmd}':\r\n{produced.TrimEnd()}\r\n-----");
            TestContext.Out.WriteLine($"[after '{cmd}']\r\n{produced}");
        }

        // ─────────────────────────────────────────────────────────────────────
        // Boot -> login(system) -> XMSG start -> Ethernet network server, with the
        // ND Ethernet II controller Device log captured across the whole sequence.
        //
        // This is a CAPTURE/observation harness (Ronny: "see what happens"): it hard-
        // asserts only the preconditions it needs (boot RUNNING, login @). It does NOT
        // assert on the XMSG / START-NETWORK-SERVER outcome - that outcome is exactly
        // what the captured Ethernet log is here to reveal.
        // ─────────────────────────────────────────────────────────────────────
        // ─────────────────────────────────────────────────────────────────────
        // START-XMSG must not halt SINTRAN. Reproduces the 2026-09-26 report on the
        // TCP pack: "@SINTRAN-SERVICE-PROGRAM / START-XMSG" answered
        // "System malfunction. Sintran halt in ERRFATAL. L-reg: 072013 ... Level: 000016".
        // Point ND_SINTRAN_IMAGE at the pack to test; the file is only read.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Boot_Login_StartXmsg_MustNotHalt()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            int atSin = ConsoleLength();
            CmdAndCapture("sintran-service-program", 4_000);
            CmdAndCapture("start-xmsg", 15_000);
            string produced = ConsoleText().Substring(atSin);
            TestContext.Out.WriteLine("---- console from SINTRAN-SERVICE-PROGRAM on ----");
            TestContext.Out.WriteLine(produced);

            Assert.That(produced, Does.Not.Contain("Sintran halt"),
                "START-XMSG halted SINTRAN. Console: " + produced);
            Assert.That(produced, Does.Contain("XMSG started").IgnoreCase,
                "START-XMSG did not report 'XMSG started'. Console: " + produced);
        }

        /// <summary>Boot to the banner and log in as SYSTEM with an empty password; returns at the '@' prompt.</summary>
        private void BootAndLoginSystem()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");
            // SINTRAN prints ENTER only after an ESC, and right after the banner the console is still
            // busy (ERS3WD start-up message). One ESC can be swallowed; send one every 5 s until
            // the prompt appears.
            RunFor(1000);
            bool gotEnter = false;
            for (int attempt = 0; attempt < 8 && !gotEnter; attempt++)
            {
                int atEsc = ConsoleLength();
                _machine.SerialDataOutput(ESC);
                gotEnter = RunUntilAny(atEsc, 5_000, "ENTER") >= 0;
            }
            Assert.That(gotEnter, Is.True, "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");
        }

        // The 2026-09-26 report came from the pack's own (SYSTEM)TCP-BOOT:MODE, whose first
        // real commands are @BATCH, @BATCH, then @SINTRAN-SERVICE-PROGRAM / START-XMSG. Typed
        // by hand, START-XMSG alone works (Boot_Login_StartXmsg_MustNotHalt). These two tests
        // separate "the mode file" from "two batch processors started first".
        [Test]
        public void Boot_Login_ModeTcpBoot_MustNotHalt()
        {
            BootAndLoginSystem();
            // ND_MODE_FILE names another mode file on the pack (default: the real TCP-BOOT:MODE),
            // so variants of the same file can be compared one knob at a time.
            string modeFile = Environment.GetEnvironmentVariable("ND_MODE_FILE") ?? "tcp-boot:mode";
            int at = ConsoleLength();
            CmdAndCapture("mode " + modeFile + ",,", 90_000);
            string produced = ConsoleText().Substring(at);
            TestContext.Out.WriteLine("---- console from MODE on ----");
            TestContext.Out.WriteLine(produced);
            Assert.That(produced, Does.Not.Contain("Sintran halt"),
                "MODE TCP-BOOT:MODE halted SINTRAN. Console: " + produced);
            Assert.That(produced, Does.Contain("XMSG started").IgnoreCase,
                "MODE TCP-BOOT:MODE did not report 'XMSG started'. Console: " + produced);
        }

        [Test]
        public void Boot_Login_BatchBatch_StartXmsg_MustNotHalt()
        {
            BootAndLoginSystem();
            int at = ConsoleLength();
            CmdAndCapture("batch", 4_000);
            CmdAndCapture("batch", 4_000);
            CmdAndCapture("sintran-service-program", 4_000);
            CmdAndCapture("start-xmsg", 15_000);
            string produced = ConsoleText().Substring(at);
            TestContext.Out.WriteLine("---- console from BATCH on ----");
            TestContext.Out.WriteLine(produced);
            Assert.That(produced, Does.Not.Contain("Sintran halt"),
                "BATCH, BATCH, START-XMSG halted SINTRAN. Console: " + produced);
            Assert.That(produced, Does.Contain("XMSG started").IgnoreCase,
                "START-XMSG after two BATCH did not report 'XMSG started'. Console: " + produced);
        }

        [Test]
        public void Boot_Login_StartXmsg_And_EthernetServer_CaptureControllerLog()
        {
            // 1) Boot to the SINTRAN banner.
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            // 2) Wake the login prompt and log in as SYSTEM with an empty password.
            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type(""); // empty password, just CR
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            // 3) Arm the Ethernet-controller Device-log capture now that we are at '@'.
            ArmEthCapture();

            // 4) Ronny's XMSG + Ethernet-server bring-up sequence. Settle windows are generous
            //    because some of these (start-x, START-NETWORK-SERVER) do real work / emit errors.
            CmdAndCapture("sin", 4_000);                       // enter SINTRAN service program
            CmdAndCapture("start-x", 10_000);                  // start XMSG
            CmdAndCapture("exit", 4_000);                      // leave service program
            CmdAndCapture("rt enns0", 6_000);                  // RT-load the Ethernet network server
            CmdAndCapture("x", 6_000);                          // enter the XMSG command program (X-C:)
            // LIVE-VERIFIED working bring-up (Ronny 2026-07-23): define the remote host FIRST,
            // then start-net-server with the server name as its own field and ,, to answer the
            // "Window size?" / "Wide Area Network (Y/N)?" dialog inline. This reaches
            // "** XROUT: Network server ENNS0 started, sysid 9800 **".
            // FULL network bring-up (Ronny 2026-07-23) - define the remote systems, start the
            // server (answering Y to WAN this time), then define the network CONNECTION and the
            // SYSTEM ROUTES so XROUT actually has somewhere to route. Only with routes in place
            // does XROUT emit real Ethernet datagrams toward the remotes -> [ETH-TX] on the wire.
            CmdAndCapture("DEF-REMOTE,,D100 100", 3_000);
            CmdAndCapture("DEF-REMOTE,,D102 102", 3_000);
            CmdAndCapture("DEF-REMOTE,,D103 103", 3_000);
            CmdAndCapture("DEFINE-REMOTE,,D2XX  17848", 3_000);
            CmdAndCapture("DEFINE-REMOTE,,A101  23772", 3_000);
            CmdAndCapture("DEFINE-REMOTE,,A102  21190", 3_000);
            CmdAndCapture("DEFINE-REMOTE,,A103  22979", 3_000);
            CmdAndCapture("start-net-server,enns0,,,Y", 15_000);              // start ENNS0, WAN=Y
            CmdAndCapture("DEFINE-NETWORK-CONNECTION D2XX,ENNS0,,0,0,0,0", 4_000);
            CmdAndCapture("DEFINE-SYSTEM-ROUTE,,A101 D2XX", 3_000);
            CmdAndCapture("DEFINE-SYSTEM-ROUTE,,A102 D2XX", 3_000);
            CmdAndCapture("DEFINE-SYSTEM-ROUTE,,A103 D2XX", 3_000);
            CmdAndCapture("list-remote-sys", 4_000);
            CmdAndCapture("list-serv,,", 4_000);      // list servers (expect ENNS0 running)
            CmdAndCapture("list-ver,,,", 4_000);      // list versions (XMSG M00 / ENNS0 B01 = 210580)
            // TRIGGER: List-Routing-Info makes XROUT probe the routed remote D2XX over the LAN.
            // This is the command that actually puts COSMOS Ethernet frames on the wire, so it
            // is where we expect [ETH-TX] in the controller log and captured frames on ND_PCAP_IF.
            EthMark("List-Routing-Info -> expect [ETH-TX] frames toward remote D2XX");
            CmdAndCapture("List-Routing-Info,,,", 10_000);
            // Settle so the routing exchange (and any reply/retry traffic) is fully captured.
            EthMark("post-routing-info settle - watching for [ETH-TX] frames");
            RunFor(20_000);

            // 4b) RX PROBE - ENNS0 is up and the firmware/LANCE are configured (TX worked above).
            // Inject a REAL captured COSMOS connect-to frame (node 102 -> node 100) straight into the
            // card's LANCE receive path and measure the disposition delta, to reproduce the
            // "RX not forwarded up the stack" case with a fully-configured firmware.
            byte[] rxFrame = new byte[]
            {
                0x08,0x00,0x26,0x64,0x00,0x00, 0x08,0x00,0x26,0x66,0x00,0x00, 0x00,0x0e,
                0xa8,0xa8,0x03,0x0b,0x02,0x0f, 0x00,0x00,0x00,0x00,0x25,0xbc,0x00,0x66,
                0x00,0x01,0xcf,0x32, 0x00,0x00,0x00,0x00,0x00,0x05,0x00,0x20, 0x00,0x00,
                0x00,0x00,0x00,0x00,0x00,0x00, 0x00,0x00,0x00,0x00,0x00,0x00,0x00,0x00,
                0x00,0x00,0x00,0x00
            };
            var lance = _eth.Lance;
            byte[] mac = lance.GetPhysicalAddress();
            long accB = lance.RxAccepted, filtB = lance.RxFiltered, missB = lance.RxMissed, offB = lance.RxDroppedRxOff, enqB = _eth.RxPackets;
            EthMark($"RX-PROBE-BEGIN cardMAC={mac[0]:X2}:{mac[1]:X2}:{mac[2]:X2}:{mac[3]:X2}:{mac[4]:X2}:{mac[5]:X2}");
            // Deliver through the LIVE path: a backend queue -> the shared host path (polled from the
            // card's Clock, on the emulation thread) -> EnqueueReceivedPacket. This is exactly what pcap does on the
            // real machine (which the earlier direct-inject probe bypassed).
            var probeBackend = new FakeEthernetBackend();
            _eth.AttachNetwork(probeBackend, "probe");
            // BURST like the live connect-to (node 100 retransmits ~11x at ~100ms). This reproduces
            // the receive load and reveals whether the XMSG receive-buffer pool ($188C6) drains:
            // watch the [68K-RX] DELIVERED vs DISCARDED / POOL EMPTY lines across the burst.
            for (int k = 0; k < 12; k++)
            {
                probeBackend.Inject(rxFrame, rxFrame.Length);
                RunFor(200); // ~ the live retransmit cadence; let each RCVCOMPLETE run
            }
            RunFor(10_000); // settle so any ND-100 buffer reposting / replies land
            string rxResult =
                $"[RX-PROBE] cardMAC={mac[0]:X2}:{mac[1]:X2}:{mac[2]:X2}:{mac[3]:X2}:{mac[4]:X2}:{mac[5]:X2}" +
                $" enqueued+{_eth.RxPackets - enqB} accepted+{lance.RxAccepted - accB} filtered+{lance.RxFiltered - filtB}" +
                $" missed+{lance.RxMissed - missB} rx-off+{lance.RxDroppedRxOff - offB}";
            EthMark("RX-PROBE-END " + rxResult);
            TestContext.Out.WriteLine(rxResult);

            // 5) Final state snapshot + flush.
            EthMark("sequence complete");
            DisarmEthCapture();

            TestContext.Out.WriteLine($"Ethernet controller log written to: {EthLogPath}");
            TestContext.Out.WriteLine($"Full console transcript written to:  {ConsolePath}");

            // Assert only that the capture file was produced (the CONTENT is the deliverable).
            Assert.That(File.Exists(EthLogPath), Is.True, "Ethernet controller log file was not written");
        }
        // -------------------------------------------------------------------
        // XROUT REGISTRY probe: boot -> login -> XMSG -> START-TADADM -> COSMOS
        // basic module -> list-servers.
        //
        // WHY: the registry "logical port" per server name is NOT a well-known
        // constant. On this image *XM-FIDO registers on port 3 and *XM-ENNS0 on
        // 4, while a COSMOS-installed machine shows *XM-FIDO on 4 - i.e. the
        // number is just the kernel port-table index of whatever port the server
        // opened, so it moves with load order. This test starts the COSMOS
        // products that ship on this image (TADADM, then the COS-START-E04
        // module: XFTRAD / COSPO / FSART) and lists the registry, so the names
        // AND the order-dependence can be read off one system.
        //
        // Capture harness: asserts only the preconditions (boot, login). The
        // registry listing is the deliverable and is written to RegistryPath.
        // -------------------------------------------------------------------
        [Test]
        public void Boot_Login_StartXmsg_StartCosmos_ListServers()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            ArmEthCapture();

            // XMSG first - COS-START-E04:MODE says to run it only once X-message
            // and TADADM are up.
            CmdAndCapture("sin", 4_000);
            CmdAndCapture("start-x", 10_000);
            CmdAndCapture("exit", 4_000);

            // Registry BEFORE the COSMOS products - expect only what XMSG itself
            // registered, which is the baseline for the order-dependence claim.
            CmdAndCapture("x", 4_000);
            CmdAndCapture("list-serv,,", 4_000);
            CmdAndCapture("exit", 3_000);

            // Define a name for the LOCAL system before starting COSMOS. Without it COSPO
            // aborts with "Cannot get local machine name" - observed on the previous run.
            CmdAndCapture("x", 4_000);
            CmdAndCapture("DEF-REMOTE,,D100 100", 4_000);
            CmdAndCapture("exit", 3_000);

            // START-TADADM is a plain SINTRAN command on this image (see its own
            // LOAD-MODE:MODE, which calls it right after XMSG-START:MODE).
            CmdAndCapture("START-TADADM", 8_000);

            // The COSMOS basic module, run product by product rather than via
            // COS-START-E04:MODE. That master script aborts partway: it calls
            // COS-DEF-PRIN-E:MODE and COS-FA-SERV-E:MODE by UNVERSIONED name, and this image
            // only carries the E02/E04 files, so "NO SUCH FILE NAME" kills the batch job
            // before the file-access server is ever reached.
            CmdAndCapture("ABORT XFTRAD", 4_000);
            CmdAndCapture("RT XFTRAD", 6_000);                       // file transfer -> *XFTRA
            CmdAndCapture("RTON COSPO", 6_000);                      // spooling      -> *COSPO
            CmdAndCapture("START-SPOOLING COSMOS-SPOOLING", 8_000);
            CmdAndCapture("MODE (UTILITY)COS-FA-SERV-E04:MODE,,,", 30_000);  // file access

            // Registry AFTER - the names and the ports they landed on.
            CmdAndCapture("x", 4_000);
            CmdAndCapture("list-serv,,", 6_000);
            CmdAndCapture("list-names,,,", 6_000);
            CmdAndCapture("exit", 3_000);

            EthMark("registry probe complete");
            DisarmEthCapture();

            File.WriteAllText(RegistryPath, ConsoleText());
            TestContext.Out.WriteLine($"Console transcript written to: {RegistryPath}");

            Assert.That(File.Exists(RegistryPath), Is.True, "registry transcript was not written");
        }

        // -------------------------------------------------------------------
        // NAME-LOOKUP probe: boot -> login -> XMSG -> TADADM -> the XMSG-COMMAND
        // commands that resolve a NAME rather than walk the whole table.
        //
        // WHY: XSGMG (71, "get magic number from name", privileged) and XSGIN
        // (82, "get info about name") are the last XROUT services we know only
        // from the manual - no capture, from wire or memory, contains either.
        // Everything observed so far either walks the table (XSGNI) or posts a
        // letter (XSLET), neither of which resolves a single name on demand.
        //
        // The XMSG command program exposes name/system lookups directly, so this
        // drives the candidates and lets the MON 200 trace say which service each
        // one actually emits. Deliberately a PROBE: it asserts only the
        // preconditions, because which command maps to which service is exactly
        // what is unknown. Read the produced transcript and log to find out.
        // -------------------------------------------------------------------
        [Test]
        public void Boot_Login_StartXmsg_ProbeNameLookupServices()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            ArmEthCapture();

            CmdAndCapture("sin", 4_000);
            CmdAndCapture("start-x", 10_000);
            CmdAndCapture("exit", 4_000);

            // Two system names so a lookup has both a LOCAL and a REMOTE answer to give,
            // and a registered server name (*TADADM) for the port-name lookups to find.
            CmdAndCapture("x", 4_000);
            CmdAndCapture("DEF-REMOTE,,D100 100", 4_000);
            CmdAndCapture("DEF-REMOTE,,D102 102", 4_000);
            CmdAndCapture("exit", 3_000);
            CmdAndCapture("START-TADADM", 8_000);

            CmdAndCapture("x", 4_000);

            // Ask the program to describe the lookup commands before driving them - their
            // argument syntax is NOT known, and the help text is the cheapest way to learn it
            // without guessing at prompts.
            CmdAndCapture("HELP GET-SYSTEM-NAME-OR-NUMBER", 4_000);

            // The candidates themselves. Trailing commas accept whatever defaults the program
            // offers, the same convention the registry probe uses for list-serv.
            CmdAndCapture("GET-SYSTEM-NAME-OR-NUMBER,D102,,", 6_000);
            CmdAndCapture("GET-SYSTEM-NAME-OR-NUMBER,100,,", 6_000);
            CmdAndCapture("DEABBREVIATE-SYSTEM-NAME,D10,,", 6_000);

            // The same lookup against a PORT name rather than a system name. The manual says
            // XSGIN then returns the port number as OUT parameter 1 as well as the system number
            // as parameter 2, so this is the form that exercises both outputs.
            CmdAndCapture("GET-SYSTEM-NAME-OR-NUMBER,*TADADM,,", 6_000);
            CmdAndCapture("DEABBREVIATE-SYSTEM-NAME,*TADADM,,", 6_000);

            // XSGMG is privileged, so raise privilege and repeat: if any of these commands can be
            // made to resolve a name to a MAGIC NUMBER rather than to a port/system number, this is
            // where it would show up.
            CmdAndCapture("SET-PRIVILEGED", 4_000);
            CmdAndCapture("GET-SYSTEM-NAME-OR-NUMBER,*TADADM,,", 6_000);
            CmdAndCapture("LIST-CONNECTIONS,,", 4_000);
            CmdAndCapture("D100", 6_000);       // answers the "Connection system?" prompt

            // A name lookup against the registry rather than the system table.
            CmdAndCapture("LIST-NAMES,,,", 6_000);
            CmdAndCapture("exit", 3_000);

            EthMark("name-lookup probe complete");
            DisarmEthCapture();

            File.WriteAllText(NameLookupPath, ConsoleText());
            TestContext.Out.WriteLine($"Console transcript written to: {NameLookupPath}");

            Assert.That(File.Exists(NameLookupPath), Is.True, "name-lookup transcript was not written");
        }

        // -------------------------------------------------------------------
        // RAW XROUT REQUEST BUILDER discovery.
        //
        // WHY: XSGMG (71, get magic number from name) is the last XROUT service
        // with no capture, and the name-lookup probe established that no ordinary
        // XMSG-COMMAND command issues it - not even privileged. What the program
        // DOES have is a hand-assembly path: Open-Port, Get-Message-Space,
        // Clear-Buffer, Fill-Output-Buffer, Append-Integer, Append-String,
        // Buffer-Ready, Route-Message, Receive-Message, Decode-Buffer. That can
        // build service 71 directly.
        //
        // Their argument syntax is documented NOWHERE - not in the command
        // reference, not in the COSMOS guide. So this test types each command
        // bare and records the prompt it asks, with a blank line after each to
        // back out. It is a DISCOVERY run: it asserts only the preconditions,
        // and its output is the transcript, which tells us what to type next.
        // -------------------------------------------------------------------
        [Test]
        public void Boot_Login_StartXmsg_ProbeRawXroutRequestBuilder()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            ArmEthCapture();

            CmdAndCapture("sin", 4_000);
            CmdAndCapture("start-x", 10_000);
            CmdAndCapture("exit", 4_000);

            // A registered server name for the hand-built request to resolve.
            CmdAndCapture("START-TADADM", 8_000);

            CmdAndCapture("x", 4_000);

            // FIRST get the command list this build actually has. XMSG-COMMAND-REFERENCE.md lists
            // commands that do NOT exist here (every builder command answered "Command not
            // recognised", and so did SET-PRIVILEGED), so the program's own '?' is the only
            // trustworthy inventory. Its banner points at it: "Type ? to get a list of the new
            // commands."
            CmdAndCapture("?", 12_000);

            // The builder commands are NOT absent - they are gated behind advanced mode. Without
            // it every one answers "Command not recognised"; with it the prompt becomes X-C(Adv):
            // and they run. (DEBUG-MODE-ON is deliberately NOT used: it prompts for dump files
            // that do not exist on this image and errors out.)
            CmdAndCapture("SET-ADVANCED-MODE", 4_000);

            // Then privilege: OPEN-PORT in advanced mode alone answers
            // "XMSG error code: -27: Privileged function called without privilege".
            ProbePrompt("SET-PRIVILEGED");
            ProbePrompt("PRIVILEGED");

            // With both gates open, learn what each builder command prompts for. Their argument
            // syntax is documented nowhere, so the transcript IS the documentation.
            // Now hand-assemble an XSGMG (71) request: "get magic number from name" for *TADADM.
            // The prompts below were learned by typing each command bare in a previous run; they
            // are documented nowhere else. Each answer is its own line because the program asks
            // one question at a time.
            CmdAndCapture("OPEN-PORT", 5_000);           // -> "New Port no: N"
            CmdAndCapture("GET-MESSAGE-SPACE", 3_000);   // -> "No. of bytes?"
            CmdAndCapture("100", 5_000);                 // -> "Current message: <address>"

            // Read the port and message address back from the console instead of hard-coding
            // them. They have come out as 5 and 161605 on every run so far, but they are values
            // the system hands us - a port index and a buffer address - and nothing guarantees
            // they stay put across images, configurations or startup order.
            string port = LastMatch(@"New Port no:\s*(\d+)", "5");
            string message = LastMatch(@"Current message:\s*(\d+)", "161605");
            TestContext.Out.WriteLine($"[builder] port={port} message={message}");

            // Bind the reserved message to our port BEFORE assembling. SET-CURRENT-MESSAGE asks
            // TWO questions - "Message address?" then "Port no?" - and an earlier run answered
            // only the first, so the next command was eaten as the port and the call failed with
            // "Illegal parameter(s)". That attempt proved nothing; this is the real test of the
            // hypothesis that BUFFER-READY writes into the task's CURRENT message.
            CmdAndCapture("SET-CURRENT-MESSAGE", 3_000);
            CmdAndCapture(message, 3_000);
            CmdAndCapture(port, 4_000);

            CmdAndCapture("CLEAR-BUFFER", 4_000);        // start a fresh request buffer

            // FILL-OUTPUT-BUFFER is NOT the missing link and is no longer called: "Automatic? YES"
            // then asks "No. of bytes?" and fills the buffer with generated bytes - a test-data
            // generator. It was previously left in answered-blank, which also risked leaving the
            // buffer in a half-set state before the real assembly.

            CmdAndCapture("APPEND-STRING", 3_000);       // -> "Parameter no?"
            CmdAndCapture("1", 3_000);                   // XSGMG IN parameter 1 = the name
            CmdAndCapture("*TADADM", 4_000);             // -> "Text?"

            CmdAndCapture("BUFFER-READY", 3_000);        // -> "Ref. no?"  (the serial number)
            CmdAndCapture("1", 3_000);
            CmdAndCapture("71", 5_000);                  // -> "Service no?" 71 = XSGMG

            CmdAndCapture("LIST-BUFFER", 5_000);         // show what we assembled before sending

            // DECISIVE: does the MESSAGE hold anything, or only the output buffer? XROUT answers
            // status 8 (too short) to a routed message and status 6 (missing mandatory parameter)
            // to a sent one, which suggests the header reaches it but the parameters do not.
            // MESSAGE-STATUS reports the message's own length and settles it.
            ProbePrompt("MESSAGE-STATUS");

            // "Message address?" must be the address GET-MESSAGE-SPACE printed. Leaving it blank
            // routes an EMPTY message: XROUT then answers status 8 = XRMTL, "too short message".
            CmdAndCapture("ROUTE-MESSAGE", 3_000);       // -> "From port no?" then "Message address?"
            CmdAndCapture("5", 3_000);                   // the port OPEN-PORT handed us
            // 17060 is the OUTPUT BUFFER address LIST-BUFFER reports - the assembled request.
            // Answering with the MESSAGE address (161605) instead routes an empty message and
            // XROUT replies status 8 = XRMTL, "too short message".
            CmdAndCapture(message, 6_000);

            CmdAndCapture("RECEIVE-MESSAGE", 3_000);     // -> "Port no?" then "Wait?"
            CmdAndCapture(port, 3_000);
            CmdAndCapture("YES", 8_000);

            CmdAndCapture("DECODE-BUFFER", 3_000);       // -> "Input buffer?"
            CmdAndCapture("YES", 6_000);

            // ── SECOND ATTEMPT: SEND-MESSAGE rather than ROUTE-MESSAGE ──
            // FOUR prompts, not three: "To port/magic no?", "System?", "From port no?",
            // "Message address?". Two earlier attempts fed the wrong number of answers and the
            // next command was swallowed as an argument, so this candidate has never actually
            // run. XROUT is the destination and every traced route to it shows a receiving port
            // of 0x00000000, so 0 is the address; system 0 means the local one.
            CmdAndCapture("CLEAR-BUFFER", 3_000);
            CmdAndCapture("APPEND-STRING", 3_000);
            CmdAndCapture("1", 3_000);
            CmdAndCapture("*TADADM", 4_000);
            CmdAndCapture("BUFFER-READY", 3_000);
            CmdAndCapture("1", 3_000);
            CmdAndCapture("71", 5_000);

            CmdAndCapture("SEND-MESSAGE", 3_000);
            CmdAndCapture("0", 3_000);                   // To port/magic no? - XROUT
            CmdAndCapture("0", 3_000);                   // System? - local
            CmdAndCapture(port, 3_000);                  // From port no?
            CmdAndCapture(message, 6_000);               // Message address?

            CmdAndCapture("RECEIVE-MESSAGE", 3_000);
            CmdAndCapture(port, 3_000);
            CmdAndCapture("YES", 8_000);
            CmdAndCapture("DECODE-BUFFER", 3_000);
            CmdAndCapture("YES", 6_000);
            CmdAndCapture("LIST-BUFFER", 6_000);

            CmdAndCapture("exit", 3_000);

            EthMark("raw request builder probe complete");
            DisarmEthCapture();

            File.WriteAllText(RawBuilderPath, ConsoleText());
            TestContext.Out.WriteLine($"Console transcript written to: {RawBuilderPath}");

            Assert.That(File.Exists(RawBuilderPath), Is.True, "raw-builder transcript was not written");
        }

        // -------------------------------------------------------------------
        // FILE-TRANSFER probe: boot -> XMSG -> COSMOS -> @TRANSFER-FILE.
        //
        // WHY: *XFTRA and the *FA-* family are the last XMSG services whose
        // working traffic has never been captured - we have their registrations
        // and nothing else, and our own notes describe their purpose as inferred
        // from their names.
        //
        // ND-30.025.02 COSMOS Operator Guide section 6.2 documents the client:
        // TRANSFER-FILE is an ordinary program, and it carries its OWN
        // DEBUGPRINT-ON and DECODE-BUFFER commands. So this turns debug print on
        // first, then drives the commands that talk to a remote system, and lets
        // both the console and the MON 200 trace record what happens.
        //
        // A DISCOVERY run: it asserts only the preconditions. Argument prompts
        // are unknown, so commands are typed bare first and the transcript is
        // the deliverable.
        // -------------------------------------------------------------------
        [Test]
        public void Boot_Login_StartCosmos_ProbeFileTransfer()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            RunFor(1000);
            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("system");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'system' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            ArmEthCapture();

            CmdAndCapture("sin", 4_000);
            CmdAndCapture("start-x", 10_000);
            CmdAndCapture("exit", 4_000);

            // A local name, and a REMOTE one for the transfer to aim at. The remote does not have
            // to answer: the request leaving this machine is what we are here for.
            CmdAndCapture("x", 4_000);
            CmdAndCapture("DEF-REMOTE,,D100 100", 4_000);
            CmdAndCapture("DEF-REMOTE,,D102 102", 4_000);
            CmdAndCapture("exit", 3_000);

            CmdAndCapture("START-TADADM", 8_000);
            CmdAndCapture("ABORT XFTRAD", 4_000);
            CmdAndCapture("RT XFTRAD", 8_000);          // the *XFTRA daemon

            // The client program (COSMOS Operator Guide 6.2).
            CmdAndCapture("TRANSFER-FILE", 10_000);

            // NOTE: this image carries version E02 (1987), NOT the version B (1983) the COSMOS
            // Operator Guide documents. DEBUGPRINT-ON, DECODE-BUFFER, CHECKOUT, LIST-ALL-COMMANDS
            // and LIST-VARIABLES all answer "Illegal command" here - the command set shrank between
            // versions. So there is no built-in buffer dump to lean on, and the MON 200 trace is
            // the instrument.

            // Point at the remote system. Three prompts: system, user, password.
            CmdAndCapture("SET-DEFAULT-REMOTE-SYSTEM", 4_000);
            CmdAndCapture("D102", 3_000);
            CmdAndCapture("SYSTEM", 3_000);
            CmdAndCapture("", 6_000);

            // Attempt the transfer. Two prompts: To, then From. D102 cannot answer - nothing is
            // listening - but the REQUEST leaving this machine is the capture we came for.
            //
            // Syntax, from ND-60.163.4 COSMOS User Guide (the program's own "?" help):
            //     SYSTEM(REMOTE-USER(PASSWORD)).(DIRECTORY:USER)FILENAME:TYPE
            // The separator between access information and file name is a DOT, not a colon, and a
            // file that does not exist yet must be QUOTED so SINTRAN creates it. Getting either
            // wrong fails locally, before anything reaches the network: a colon gives "ILLEGAL
            // CHARACTER IN PARAMETER" and an unquoted new name gives "NO SUCH FILE NAME".
            CmdAndCapture("TRANSFER-FILE", 4_000);
            CmdAndCapture("D102(SYSTEM).\"XMSG-COPY:BATC\"", 3_000);
            CmdAndCapture("(SYSTEM)XMSG-STARTEX:BATC", 30_000);

            CmdAndCapture("EXIT", 5_000);

            EthMark("file-transfer probe complete");
            DisarmEthCapture();

            File.WriteAllText(FileTransferPath, ConsoleText());
            TestContext.Out.WriteLine($"Console transcript written to: {FileTransferPath}");

            Assert.That(File.Exists(FileTransferPath), Is.True, "file-transfer transcript was not written");
        }

        // -------------------------------------------------------------------
        // REMOTE FILE ACCESS probe, SINTRAN K only.
        //
        // WHY: *FA-SERVER and the *FA-* family are the last XMSG services with
        // no captured traffic. Remote file access is the client half, and it
        // cannot run on the L or M packs at all - SINTRAN gates the COSMOS File
        // User at revision F and we only have E media. K's documented minimum is
        // D, and a live K image lists remote files successfully, so this is the
        // only place the *FA-SERVER protocol can be elicited.
        //
        // The K image starts XMSG, TADADM and the COSMOS products from its boot
        // batch job, so no product bring-up is needed here - just log in and use
        // remote file syntax.
        //
        // A capture run: it asserts the preconditions and that the machine got
        // far enough to answer, then leaves the transcript and the MON 200 trace
        // as the deliverable.
        // -------------------------------------------------------------------
        [Test]
        public void Boot_ProbeRemoteFileAccess_OnK()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            // The boot batch job runs BEFORE the login prompt on this image, so give it room to
            // finish starting XMSG and the COSMOS products.
            RunFor(20_000);

            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("sys");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'sys' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            ArmEthCapture();

            // Confirm the boot job really did bring the servers up. *FA-SERVER registers LATE -
            // later than the rest - so this doubles as the wait for it.
            CmdAndCapture("x", 5_000);
            CmdAndCapture("LIST-SERVERS,,", 8_000);
            CmdAndCapture("exit", 3_000);

            // The LOCAL case first, as the control: this is known to work on K and proves the File
            // User is loaded and past the revision gate.
            CmdAndCapture("LIST-FILES d100(system).,,", 15_000);

            // The REMOTE case - the capture we are here for. D102 has no peer, so this will fail;
            // what matters is the request the File User emits on its way out, which the MON 200
            // trace records. On L the equivalent file-TRANSFER attempt died instantly with
            // "No access to remote system"; here it times out instead, which means something is
            // actually sent and waited on.
            CmdAndCapture("LIST-FILES d102(system).,,", 60_000);

            // A single remote file rather than a directory listing, in case the two take different
            // paths through the protocol.
            CmdAndCapture("FILE-STATISTICS d102(system).SINTRAN:DATA,,", 60_000);

            EthMark("remote file access probe complete");
            DisarmEthCapture();

            File.WriteAllText(RemoteFileAccessPath, ConsoleText());
            TestContext.Out.WriteLine($"Console transcript written to: {RemoteFileAccessPath}");

            Assert.That(File.Exists(RemoteFileAccessPath), Is.True, "remote-file-access transcript was not written");
        }

        // -------------------------------------------------------------------
        // FILE TRANSFER probe, re-run on the SINTRAN K image.
        //
        // WHY: the *XFTRA request was first captured on L, where the File User
        // is blocked by the revision-F gate. K is the only pack where the whole
        // COSMOS file machinery is actually live, so the same command may not
        // produce the same letter. Two questions this answers that one capture
        // on one image could not:
        //
        //   1. Is the *XFTRA request identical on K and L? If it is, the
        //      tagged-parameter form is the protocol and not an artefact of a
        //      half-installed product.
        //   2. Which byte of the letter carries which input? The requests below
        //      vary exactly ONE thing at a time from the baseline - source
        //      file, remote user, remote system, then a plain repeat - so the
        //      MON 200 trace can be diffed field by field. The repeat is the
        //      control for the "is something a per-request counter?" question
        //      left open by the *FA-SERVER capture, where a trailer byte
        //      stepped 06 -> 08 -> 0A.
        //
        // D101 and D102 have no peer, so every transfer fails. The REQUEST
        // leaving this machine is the deliverable, not the outcome.
        //
        // Prompt counts matter: SET-DEFAULT-REMOTE-SYSTEM takes three answers
        // (system, user, password) and TRANSFER-FILE takes two (To, From).
        // Answering too few leaves the program sitting at a prompt where it
        // silently swallows the NEXT command - which has already invalidated
        // two experiments in this investigation.
        // -------------------------------------------------------------------
        [Test]
        public void Boot_ProbeFileTransfer_OnK()
        {
            Assert.That(RunUntil("SINTRAN III RUNNING", 300_000), Is.True,
                "expected the 'SINTRAN III RUNNING' banner within 5 min");

            // The boot batch job runs BEFORE the login prompt on this image, so give it room to
            // finish starting XMSG and the COSMOS products.
            RunFor(20_000);

            _machine.SerialDataOutput(ESC);
            Assert.That(RunUntilAny(ConsoleLength(), 30_000, "ENTER"), Is.GreaterThanOrEqualTo(0),
                "ESC should wake the login prompt (ENTER)");
            int atUser = ConsoleLength();
            Type("sys");
            Assert.That(RunUntilAny(atUser, 30_000, "PASSWORD"), Is.GreaterThanOrEqualTo(0),
                "user 'sys' should reach PASSWORD");
            int atPw = ConsoleLength();
            Type("");
            Assert.That(RunUntilAny(atPw, 30_000, "@"), Is.GreaterThanOrEqualTo(0),
                "empty password should reach the '@' command prompt");

            ArmEthCapture();

            // Confirm what the boot job brought up, and add a SECOND remote system so the request
            // can be varied by destination. D102 is already defined by the boot job.
            CmdAndCapture("x", 5_000);
            CmdAndCapture("LIST-SERVERS,,", 8_000);
            CmdAndCapture("DEF-REMOTE,,D101 101", 4_000);
            CmdAndCapture("exit", 3_000);

            // The *XFTRA daemon has to be running for the local half to build a request at all.
            CmdAndCapture("RT XFTRAD", 8_000);

            CmdAndCapture("TRANSFER-FILE", 10_000);

            // Point at the remote system: system, user, password.
            CmdAndCapture("SET-DEFAULT-REMOTE-SYSTEM", 4_000);
            CmdAndCapture("D102", 3_000);
            CmdAndCapture("SYSTEM", 3_000);
            CmdAndCapture("", 6_000);

            // Baseline. Syntax from ND-60.163.4 COSMOS User Guide:
            //     SYSTEM(REMOTE-USER(PASSWORD)).(DIRECTORY:USER)FILENAME:TYPE
            // The separator before the file name is a DOT, not a colon, and a file that does not
            // exist yet must be QUOTED so SINTRAN creates it.
            //
            // The SOURCE must be a file that exists ON THIS PACK. TRANSFER-FILE opens the source
            // FIRST and gives up locally if it is missing, so a bad source means nothing at all
            // reaches the network - the first run of this test lost four of five requests that
            // way, because the L pack's XMSG-STARTEX:BATC does not exist on K. SINTRAN:DATA and
            // RONNY:TXT are both present here (verified by LIST-FILES d100(system).).
            EthMark("xftra K: baseline");
            CmdAndCapture("TRANSFER-FILE", 4_000);
            CmdAndCapture("D102(SYSTEM).\"XMSG-COPY:BATC\"", 3_000);
            CmdAndCapture("(SYSTEM)SINTRAN:DATA", 30_000);

            // VARY 1: the source file only. Everything else is the baseline.
            EthMark("xftra K: vary source file");
            CmdAndCapture("TRANSFER-FILE", 4_000);
            CmdAndCapture("D102(SYSTEM).\"XMSG-COPY:BATC\"", 3_000);
            CmdAndCapture("(SYSTEM)RONNY:TXT", 30_000);

            // VARY 2: the destination NAME and TYPE only. The first capture carried a parameter
            // holding "SYMB" whose origin was not clear; this pins whether it follows the
            // destination type.
            EthMark("xftra K: vary destination name");
            CmdAndCapture("TRANSFER-FILE", 4_000);
            CmdAndCapture("D102(SYSTEM).\"OTHER-COPY:SYMB\"", 3_000);
            CmdAndCapture("(SYSTEM)SINTRAN:DATA", 30_000);

            // VARY 3: the remote user only.
            EthMark("xftra K: vary remote user");
            CmdAndCapture("TRANSFER-FILE", 4_000);
            CmdAndCapture("D102(RT).\"XMSG-COPY:BATC\"", 3_000);
            CmdAndCapture("(SYSTEM)SINTRAN:DATA", 30_000);

            // VARY 4: the remote system only - 101 instead of 102. This one also shows up in
            // XROUT's own routing word, so it is the anchor for reading the system number.
            EthMark("xftra K: vary remote system");
            CmdAndCapture("TRANSFER-FILE", 4_000);
            CmdAndCapture("D101(SYSTEM).\"XMSG-COPY:BATC\"", 3_000);
            CmdAndCapture("(SYSTEM)SINTRAN:DATA", 30_000);

            // CONTROL: an exact repeat of the baseline. Any byte that differs from the baseline
            // request is a function of the request COUNT, not of any input.
            EthMark("xftra K: repeat of baseline");
            CmdAndCapture("TRANSFER-FILE", 4_000);
            CmdAndCapture("D102(SYSTEM).\"XMSG-COPY:BATC\"", 3_000);
            CmdAndCapture("(SYSTEM)SINTRAN:DATA", 30_000);

            CmdAndCapture("EXIT", 5_000);

            EthMark("file-transfer K probe complete");
            DisarmEthCapture();

            File.WriteAllText(FileTransferKPath, ConsoleText());
            TestContext.Out.WriteLine($"Console transcript written to: {FileTransferKPath}");

            Assert.That(File.Exists(FileTransferKPath), Is.True, "file-transfer K transcript was not written");
        }

        /// <summary>Last capture of <paramref name="pattern"/> anywhere in the console so far, or
        /// <paramref name="fallback"/> if the program never printed it.</summary>
        private string LastMatch(string pattern, string fallback)
        {
            System.Text.RegularExpressions.MatchCollection m =
                System.Text.RegularExpressions.Regex.Matches(ConsoleText(), pattern);
            return m.Count > 0 ? m[m.Count - 1].Groups[1].Value : fallback;
        }

        /// <summary>Type a command bare to see what it prompts for, then send blank lines to back
        /// out so a command sitting at a prompt cannot eat the next one.</summary>
        private void ProbePrompt(string cmd)
        {
            CmdAndCapture(cmd, 5_000);
            CmdAndCapture("", 2_000);
            CmdAndCapture("", 2_000);
        }
    }
}