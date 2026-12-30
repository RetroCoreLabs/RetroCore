//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// PURPOSE: TWO-NODE COSMOS Ethernet reproduction, HLE variant. Structurally IDENTICAL to
// Nd100TwoNodeEthernetHarnessTests, but each ND100 node uses the NATIVE high-level-emulation
// Ethernet II card (NDBusEthernetIIHle) instead of the 68K/ENCOS-firmware card (NDBusEthernetII).
// This is the differential-oracle end-to-end test: the 68K harness is the byte-accurate oracle,
// this one drives the SAME SINTRAN bring-up ladder through the C# brain to show exactly how far
// the HLE card carries the two-node connect-to.
//
// Both cards are created as "ETHHLE" (same bus address / IDENT / level as "ETH") and wired to a
// single in-process Ethernet segment (InProcessEthernetWire, NO host NIC, NO sockets). The HLE
// card exposes the SAME differential surface via its shared base NDBusEthernetIIShared:
// Am7990Lance Lance, TxPackets/TxBytes/RxPackets/RxBytes, AttachNetwork(IEthernetBackend),
// GetRecentFrames(int), plus DebugPeek/PokeDram* for direct mailbox inspection. It has NO 68K
// CPU / MemoryMap / Is68KRunning members (there is no 68000 here) - none are used below.
//
// LONG-RUNNING integration test - [Explicit].
//

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;   // MachineEnvironment
using RetroCore.Buses.NDBus.Network;   // InProcessEthernetWire / InProcessEthernetBridge
using RetroCore.Machines.ND100;
using RetroCore.Buses.NDBus;     // NDBusEthernetIIHle, NDBusRTC
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;                 // Logger, Numeric
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [Explicit("Long-running TWO-node SINTRAN boot with the NATIVE HLE Ethernet II card (NDBusEthernetIIHle): boots two ND100 machines wired by an in-process Ethernet segment and drives the COSMOS connect-to between them")]
    [TestFixture]
    // One instance per test. NUnit otherwise runs every test of the class on ONE instance, and
    // this class keeps per-boot state in instance fields (the console text, _pumpedOnce, the
    // machine): the second test then found the FIRST boot's "SINTRAN III RUNNING" at once,
    // started its machine at address 0 instead of the boot address, and sent ESC to a
    // machine that had not booted - "ESC -> ENTER" failed for every test after the first
    // one in a class run, while each passed alone (measured 2026-11-23).
    [FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
    public class Nd100TwoNodeEthernetIIHleHarnessTests
    {
        // Node A boots the L image (comes up as ND system 100). Node B defaults to a distinct-sysno
        // (node-102) pack so the two cards get distinct MACs and are genuinely separate stations.
        private static readonly string ImagePathA = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L.IMG");
        // NOTE: the intended distinct-sysno node-102 pack HDLC2/BIGDISK0-L2-100.IMG
        // is LOCKED by a live process on this machine, so nodeB falls back to the same L image as
        // nodeA. That means both cards program the SAME MAC (sysno 100) - a collision the harness
        // detects and REPORTS - but it lets the full boot/login/XMSG/ENNS0/HLE-card ladder actually
        // run so we can measure how far the native HLE card drives it. Point this at a free
        // distinct-sysno pack to restore a genuine second station.
        private static readonly string ImagePathB = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L.IMG");

        private const uint MemoryKB = 4096;             // XMSG will not RT-load under 512 KB
        private const int BatchCycles = 2_000_000;      // app-like batch, matches single-node harness

        private static readonly string ScratchDir =
            Path.Combine(Path.GetTempPath(), "retrocore-nd-ethernet");
        private static readonly string LogPath = Path.Combine(ScratchDir, "two-node-ethhle-harness.txt");
        private static readonly string DevLogPath = Path.Combine(ScratchDir, "two-node-ethhle-device.txt");
        private static readonly string ConsoleAPath = Path.Combine(ScratchDir, "two-node-ethhle-consoleA.txt");
        private static readonly string ConsoleBPath = Path.Combine(ScratchDir, "two-node-ethhle-consoleB.txt");

        private InProcessEthernetWire _wire = null!;
        private EthNode _a = null!;
        private EthNode _b = null!;
        private StreamWriter? _log;

        // Device-log capture: both cards log via the global Logger. Their [ETHHLE-*]/EthII-HLE lines
        // interleave; the node prefix in our own log lines keeps them attributable.
        private StreamWriter? _dev;
        private bool _devArmed;
        private readonly object _devLock = new object();

        [SetUp]
        public void Setup()
        {
            Directory.CreateDirectory(ScratchDir);
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);   // keep the (double) boot quiet

            _log = new StreamWriter(LogPath, false) { AutoFlush = true };
            _log.WriteLine($"# TWO-NODE ND Ethernet II HLE harness - {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

            // One shared virtual Ethernet segment; one endpoint (backend) per card.
            _wire = new InProcessEthernetWire();

            _a = new EthNode("nodeA", ImagePathA, _wire, Log);
            _b = new EthNode("nodeB", ImagePathB, _wire, Log);

            // If EITHER image is missing/locked, Ignore rather than red-fail (matches single-node harness).
            if (!_a.TrySetup(out string errA)) { Assert.Ignore($"nodeA setup skipped: {errA}"); return; }
            if (!_b.TrySetup(out string errB)) { Assert.Ignore($"nodeB setup skipped: {errB}"); return; }
        }

        [TearDown]
        public void TearDown()
        {
            // Persist both SINTRAN consoles so the bring-up responses (ENNS0 start, li-rout, errors)
            // are inspectable - this is the data that shows WHY TX/RX may be zero.
            try { if (_a != null) File.WriteAllText(ConsoleAPath, _a.Console); } catch { }
            try { if (_b != null) File.WriteAllText(ConsoleBPath, _b.Console); } catch { }
            DisarmDeviceLog();
            _dev?.Dispose(); _dev = null;   // explicit (NUnit1032: field disposed in [TearDown])
            try { _a?.Dispose(); } catch { }
            try { _b?.Dispose(); } catch { }
            try { _log?.Flush(); _log?.Dispose(); } catch { }
            _log = null;
        }

        private void Log(string line)
        {
            lock (this) _log?.WriteLine(line);
            TestContext.Out.WriteLine(line);
        }

        /// <summary>Arm the global Logger at Device level and append every Device/Machine line to the
        /// device-log file. Called AFTER both logins so boot chatter does not flood it.</summary>
        private void ArmDeviceLog()
        {
            if (_devArmed) return;
            _dev = new StreamWriter(DevLogPath, false) { AutoFlush = true };
            _dev.WriteLine($"# TWO-NODE HLE device log (both cards, interleaved) - {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += OnDeviceLog;
            _devArmed = true;
        }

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

        // ---------------------------------------------------------------------
        // Interleaved two-node driver.
        // ---------------------------------------------------------------------

        /// <summary>Advance BOTH machines one batch each (interleaved) so they make progress together.</summary>
        private void PumpBoth()
        {
            _a.Pump();
            _b.Pump();
        }

        /// <summary>Interleave-pump until BOTH consoles contain their marker, or timeout. Returns true
        /// only if both markers were seen.</summary>
        private bool RunUntilBoth(string markerA, string markerB, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool okA = false, okB = false;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                PumpBoth();
                if (!okA && _a.Console.Contains(markerA)) okA = true;
                if (!okB && _b.Console.Contains(markerB)) okB = true;
                if (okA && okB) return true;
                Thread.Yield();
            }
            Log($"RunUntilBoth TIMEOUT: okA({markerA})={okA} okB({markerB})={okB}");
            return false;
        }

        /// <summary>Interleave-pump BOTH machines until node <paramref name="n"/> shows
        /// <paramref name="marker"/> in output produced since offset <paramref name="at"/>, or timeout.</summary>
        private bool WaitSince(EthNode n, int at, string marker, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                PumpBoth();
                if (n.SeenSince(at, marker)) return true;
                Thread.Yield();
            }
            Log($"WaitSince TIMEOUT: '{marker}' not seen on {n.Name}");
            return false;
        }

        /// <summary>SINTRAN login ladder for one node (both keep pumping): ESC wakes the prompt
        /// (ENTER), user 'system', empty password, reach the '@' command prompt.</summary>
        private void Login(EthNode n)
        {
            int at = n.Mark();
            n.Esc();
            WaitSince(n, at, "ENTER", 40_000);
            at = n.Mark();
            n.Type("system");
            WaitSince(n, at, "PASSWORD", 40_000);
            at = n.Mark();
            n.Type("");                 // empty password = bare CR
            WaitSince(n, at, "@", 40_000);
            Log($"{n.Name}: login reached '@'");
        }

        /// <summary>Interleave-pump for a wall-clock settle window (no marker).</summary>
        private void RunForBoth(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                PumpBoth();
                Thread.Yield();
            }
        }

        // ---------------------------------------------------------------------

        [Test]
        public void TwoNodes_HleCard_BringUp_And_ConnectTo_CaptureBothConsoles()
        {
            // 1) Boot BOTH to the SINTRAN banner. Interleaved dual boot runs ~2x slower per node
            //    than a single boot (each gets half the thread), so the window is generous.
            Log("=== phase 1: boot both nodes to 'SINTRAN III RUNNING' (HLE Ethernet II card) ===");
            bool banner = RunUntilBoth("SINTRAN III RUNNING", "SINTRAN III RUNNING", 600_000);
            Assert.That(banner, Is.True, "one or both nodes did not reach the SINTRAN banner");
            RunForBoth(1500);

            // 2) Login ladder on BOTH, mirroring the VERIFIED single-node harness:
            //    ESC wakes the prompt (ENTER) -> user 'system' -> empty password -> '@'.
            Log("=== phase 2: login 'system' on both ===");
            Login(_a);
            Login(_b);

            // 3) Bring XMSG + the Ethernet network server up on BOTH. Same command ladder the
            //    single-node harness verified; each node defines the OTHER as its remote.
            // Arm the device log now (both at '@') so the bring-up's [ETHHLE-*] lines are captured.
            ArmDeviceLog();

            Log("=== phase 3: XMSG + ENNS0 bring-up on both (Ronny's exact live ladder) ===");
            BringUpXmsg(_a);
            BringUpXmsg(_b);

            // 4) Report each card's PROGRAMMED MAC - reveals whether node B has a distinct identity.
            byte[] macA = _a.CardMac();
            byte[] macB = _b.CardMac();
            Log($"nodeA card MAC = {Mac(macA)}");
            Log($"nodeB card MAC = {Mac(macB)}");
            if (Mac(macA) == Mac(macB))
                Log("WARNING: both cards programmed the SAME MAC (same-image identity collision) - " +
                    "connect-to cannot distinguish the nodes. Give ImagePathB a distinct-sysno image.");

            // Report the HLE firmware-alive / STARTED mailbox cells directly (68K card has no equivalent
            // debug peek, but the HLE brain publishes them - this is a strong 'card booted' signal).
            Log($"nodeA HLE mailbox: {_a.HleMailbox()}");
            Log($"nodeB HLE mailbox: {_b.HleMailbox()}");

            // 5) conn-to must run at the SINTRAN '@' prompt (Ronny), NOT inside the X program.
            //    Leave X (EXIT -> '@'), then 'conn-to d102' from 100 triggers the actual LAN frames.
            Log("=== phase 5: leave X to '@', then conn-to d102 from nodeA (100) ===");
            _a.Type("EXIT"); RunForBoth(3_000);          // X-C: -> SINTRAN '@'
            _b.Type("EXIT"); RunForBoth(3_000);
            _a.Type("conn-to d102");                     // 100 -> 102 : should put frames on the wire
            RunForBoth(20_000);
            // A cross probe the other way as well (102 -> 100), per Ronny's note.
            _b.Type("conn-to d100");
            RunForBoth(20_000);

            // Re-enter X on each node to read the routing table after the connects.
            Log("=== nodeA routing view after conn-to ===");
            _a.Type("x"); RunForBoth(3_000); _a.Type("li-rout,,,"); RunForBoth(6_000);
            Log("=== nodeB routing view after conn-to ===");
            _b.Type("x"); RunForBoth(3_000); _b.Type("li-rout,,,"); RunForBoth(6_000);

            Log($"nodeA TX/RX = {_a.CardStats()}");
            Log($"nodeB TX/RX = {_b.CardStats()}");
            Log($"nodeA HLE mailbox (final): {_a.HleMailbox()}");
            Log($"nodeB HLE mailbox (final): {_b.HleMailbox()}");
            Log($"log written to: {LogPath}");

            // The deliverable is the captured log; assert only that we produced it.
            Assert.That(File.Exists(LogPath), Is.True);
        }

        /// <summary>Ronny's EXACT live XMSG/TAD/ENNS0 bring-up ladder (2026-07-24), identical on
        /// both nodes (each defines all of D100..D103 and the D100+D102 network connections; local
        /// identity - 100 vs 102 - comes from the booted image, not these commands).</summary>
        private void BringUpXmsg(EthNode n)
        {
            n.Type("SIN"); RunForBoth(4_000);            // enter SINTRAN service program
            n.Type("START-X"); RunForBoth(10_000);       // start XMSG
            n.Type("EXIT"); RunForBoth(4_000);           // leave service program
            n.Type("START-TAD"); RunForBoth(4_000);      // start TAD
            n.Type("TADA"); RunForBoth(4_000);
            n.Type("SET-AVAIL"); RunForBoth(4_000);
            n.Type("X"); RunForBoth(6_000);              // enter the XMSG command program (X-C:)

            n.Type("DEF-REMOTE,,D100 100"); RunForBoth(2_000);
            n.Type("DEF-REMOTE,,D101 101"); RunForBoth(2_000);
            n.Type("DEF-REMOTE,,D102 102"); RunForBoth(2_000);
            n.Type("DEF-REMOTE,,D103 103"); RunForBoth(2_000);
            n.Type("start-net-server,enns0,,,N"); RunForBoth(15_000);   // ENNS0 as LAN server (N)

            n.Type("DEF-NETWORK-CONN D100 ENNS0,,0,0,0,0"); RunForBoth(4_000);
            n.Type("DEF-NETWORK-CONN D102 ENNS0,,0,0,0,0"); RunForBoth(4_000);

            n.Type("List-Routing-Info,,,"); RunForBoth(10_000);
        }

        private static string Mac(byte[] m) =>
            $"{m[0]:X2}:{m[1]:X2}:{m[2]:X2}:{m[3]:X2}:{m[4]:X2}:{m[5]:X2}";

        // =====================================================================
        // EthNode - one full ND100 node (machine + HLE Ethernet card + console + wire endpoint).
        // Encapsulated so the two-node test holds TWO of these with NO per-node copy-paste.
        // =====================================================================
        private sealed class EthNode : IDisposable
        {
            private readonly string _name;
            private readonly string _imagePath;
            private readonly InProcessEthernetWire _wire;
            private readonly Action<string> _log;

            private ND100Machine _machine = null!;
            private NDBusEthernetIIHle _eth = null!;
            private InProcessEthernetBridge _endpoint = null!;

            private readonly StringBuilder _console = new StringBuilder();
            private readonly object _consoleLock = new object();
            private int _bootAddress;
            private bool _pumpedOnce;

            public EthNode(string name, string imagePath, InProcessEthernetWire wire, Action<string> log)
            {
                _name = name;
                _imagePath = imagePath;
                _wire = wire;
                _log = log;
            }

            /// <summary>Build the machine, mount the image, load the bootstrap and plug into the wire.
            /// Returns false (with a reason) if the image is missing/locked - caller Ignores.</summary>
            public bool TrySetup(out string error)
            {
                error = "";
                byte[] data;
                try { data = File.ReadAllBytes(_imagePath); }
                catch (Exception ex) { error = $"{_imagePath} not readable ({ex.GetType().Name}: {ex.Message})"; return false; }

                _machine = new ND100Machine(MachineEnvironment.Test);
                if (!_machine.SetCpuConfigValue("memory", MemoryKB.ToString())) { error = "set memory failed"; return false; }
                if (!_machine.ApplyCpuConfig()) { error = "ApplyCpuConfig failed"; return false; }

                // Same device ladder as the single-node harness (FX/SMD/TERM5/TERM6/ETHHLE0/HDLC1).
                _machine.CreateAndRegisterDevice("FX", 0);
                _machine.CreateAndRegisterDevice("SMD", 0);
                _machine.CreateAndRegisterDevice("TERM", 5);
                _machine.CreateAndRegisterDevice("TERM", 6);
                _eth = (NDBusEthernetIIHle)_machine.CreateAndRegisterDevice("ETHHLE", 0);
                _machine.CreateAndRegisterDevice("HDLC", 1);

                // Plug this card's LANCE into the shared in-process segment.
                _endpoint = _wire.CreateEndpoint(_name);
                _endpoint.Start();
                _eth.AttachNetwork(_endpoint, _endpoint.Description);

                _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

                if (!_machine.AttachDeviceFile("BD0", _imagePath, data, loadBootStrap: false))
                { error = $"mount failed: {_machine.LastAttachError}"; return false; }

                _bootAddress = _machine.LoadBootStrapperFromDevice("BD0");
                if (_bootAddress < 0) { error = "block-0 boot did not load"; return false; }

                // Wall-clock RTC pacing (interactive boot/login timing depends on it).
                var devs = _machine.systemBus?.GetIODevices16();
                if (devs != null)
                    for (int i = 0; i < devs.Count; i++)
                        if (devs[i] is NDBusRTC rtc) rtc.WallClockPacing = true;

                _log($"{_name}: setup OK (image {_imagePath})");
                return true;
            }

            private void OnConsoleChar(int deviceId, char c)
            {
                lock (_consoleLock) _console.Append(c);
            }

            public string Name => _name;

            public string Console { get { lock (_consoleLock) return _console.ToString(); } }

            /// <summary>Current console length - use as a start offset so a marker is only matched in
            /// output produced AFTER this point (avoids false hits on earlier boot text).</summary>
            public int Mark() { lock (_consoleLock) return _console.Length; }

            /// <summary>Has <paramref name="marker"/> appeared in output produced since offset <paramref name="at"/>?</summary>
            public bool SeenSince(int at, string marker)
            {
                lock (_consoleLock)
                    return _console.Length > at && _console.ToString(at, _console.Length - at).Contains(marker);
            }

            /// <summary>Send a bare ESC (wakes the SINTRAN login prompt), no CR.</summary>
            public void Esc() { _machine.SerialDataOutput((char)0x1B); }

            /// <summary>One batch of CPU execution (first batch from the boot address, then continue).</summary>
            public void Pump()
            {
                uint pc = _pumpedOnce ? 0u : (uint)_bootAddress;
                _pumpedOnce = true;
                _machine.Run(pc, BatchCycles);
            }

            /// <summary>Inject a command line into this node's console (CR-terminated).</summary>
            public void Type(string text)
            {
                for (int i = 0; i < text.Length; i++)
                    _machine.SerialDataOutput(text[i]);
                _machine.SerialDataOutput('\r');
                _log($"{_name} <- '{text}'");
            }

            public byte[] CardMac() => _eth.Lance.GetPhysicalAddress();

            public string CardStats() =>
                $"tx={_eth.TxPackets}/{_eth.TxBytes}B rx={_eth.RxPackets}/{_eth.RxBytes}B";

            /// <summary>HLE-only: read back the low-mailbox cells the brain publishes so we can SEE
            /// whether the card firmware-alive signature (0x5473 'St'), STARTED flag (0x4c0), and the
            /// postbox counter/code are set. This is the HLE analogue of "did the card boot".</summary>
            public string HleMailbox()
            {
                ushort sig = _eth.DebugPeekDramWord(0x404);
                ushort started = _eth.DebugPeekDramWord(0x4c0);
                ushort cntA = _eth.DebugPeekDramWord(0x40a);
                ushort code = _eth.DebugPeekDramWord(0x40c);
                return $"sig=0x{sig:X4} started={started} postCntA={cntA} postCode={code} int={_eth.DebugInterruptAsserted}";
            }

            public void Dispose()
            {
                try { if (_machine != null) _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar; } catch { }
                try { _endpoint?.Stop(); } catch { }
            }
        }
    }
}
