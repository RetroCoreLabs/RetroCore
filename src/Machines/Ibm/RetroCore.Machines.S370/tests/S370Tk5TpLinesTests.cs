//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base.Console;
using RetroCore.Transports.Tcp;
using NUnit.Framework;
using RetroCore.CPU.S370;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// A measuring run of TK5 (MVS 3.8J) with the communication devices its configuration has:
    /// the 3705s at 660-667 (no read-only storage file, so not loadable), the 2703 line sets at
    /// 670 (binary synchronous), 680 (Teletype), 688 (2741 correspondence) and 68C (2741 EBCD),
    /// the local 3270s at 3C0-3C7 for TCAM, and the VTAM local 3270s at 0C0-0C7 and the tape at 480 (TK5 conf/tk5.cnf and conf/tk5_default.cnf). It
    /// writes what the system says on its hardcopy log, and every I/O instruction and
    /// interruption at 3C0-3C7 and 660-68F with the CCW chain decoded, so what TP and VTAM do
    /// with these devices can be read. Not a pass/fail test of the system; it fails only when
    /// the TK5 download is missing. A second run connects a test TN3270 client to 0C0 and 3C0 once
    /// VTAM and TP are up, writes their screens, and traces the instructions after each unsolicited
    /// status (s370-3705-2703-plan.md section 1.2b).
    /// </summary>
    [TestFixture]
    public partial class S370Tk5TpLinesTests
    {
        /// <summary>Most CCWs decoded per Start I/O.</summary>
        private const int MaxChainCcws = 16;

        /// <summary>Most log lines written.</summary>
        private const int MaxLogLines = 200_000;

        /// <summary>The log of the I/O at the communication addresses.</summary>
        private readonly StringBuilder _io = new StringBuilder();

        /// <summary>IBM's read-only storage for the type 2 channel adapter, under the machine's ROMs folder (README of RetroCore.Devices.S370.Comm3705).</summary>
        private const string Ros = "3705-ROS-CA23/3705-ros-ca23.bin";

        /// <summary>Folder in %TEMP% for the volume copies, deleted after the test.</summary>
        private string _folder = string.Empty;

        /// <summary>The machine.</summary>
        private System370Machine? _machine;

        /// <summary>Lines written to the I/O log.</summary>
        private int _ioLines;

        /// <summary>Instructions run so far.</summary>
        private long _instructions;

        /// <summary>Instructions still to trace one by one; set when an unsolicited status arrives at 0C0 or 3C0.</summary>
        private long _traceLeft;

        /// <summary>Whether to run one instruction at a time (not written) until the unsolicited status arrives, so the trace starts at its interruption.</summary>
        private bool _stepUntilStatus;

        /// <summary>Instructions traced after each unsolicited status.</summary>
        private const long TraceSteps = 40_000;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-tk5tp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            _machine?.Dispose();
            _machine = null;
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // An image still open after a failed test; NUnit reports the failure itself.
            }
        }

        /// <summary>Boot TK5 to the start of TP and a little after; logs to the TK5DIAG_LOG folder (or %TEMP%).</summary>
        [Test]
        [Explicit("Copies the TK5 volumes, IPLs MVS with the 3705s, the 2703 line sets and the TCAM 3270s, and logs what TP and VTAM do with them. Long; needs the TK5 download.")]
        public void Boot_TK5_with_the_2703_line_sets_and_record_TP() => RecordTp(S370HostFiles.NoFile, "tk5tp");

        /// <summary>
        /// The same run with IBM's read-only storage for the type 2 channel adapter in the 3705s at
        /// 660-667 (plan phase 5): their own program presents the not-initialized status, and TP's
        /// activation of T07 finds a 3705 that waits for a load. Logs as tk5ros-*.
        /// </summary>
        [Test]
        [Explicit("Copies the TK5 volumes, IPLs MVS with the 3705s running IBM's read-only storage program, and logs what TP does with them. Long; needs the TK5 download and the user's 3705 ROS file.")]
        public void Boot_TK5_with_the_3705_read_only_storage_and_record_TP()
        {
            string rom = Path.Combine(RetroCorePaths.GetMachineRomsRoot("S370"), Ros);
            if (!File.Exists(rom)) Assert.Fail("The 3705 read-only storage file " + rom + " is missing. The README of RetroCore.Devices.S370.Comm3705 says where it comes from.");
            RecordTp(Ros, "tk5ros");
        }

        /// <summary>
        /// The host time of the same TK5 run with 0, 1 or 8 3705s, with and without IBM's read-only
        /// storage: the IPL and then a number of million slots (instructions and wait slots, the count
        /// <see cref="System370Machine.Run"/> takes). Prints the host seconds, the machine time
        /// reached and the 3705 instructions run, and the 3705 instructions per machine second.
        /// </summary>
        /// <param name="controllers">How many 3705s at 660 onwards.</param>
        /// <param name="withRos">Whether each 3705 has the read-only storage file.</param>
        /// <param name="millionSlots">Slots to run after the IPL, in millions.</param>
        /// <param name="runBehindMicroseconds">The coprocessor-run-behind setting: how far the 3705s may run behind, 0 = exact.</param>
        [TestCase(0, false, 30)]
        [TestCase(1, false, 30)]
        [TestCase(8, false, 30)]
        [TestCase(1, true, 30)]
        [TestCase(8, true, 30)]
        [TestCase(0, false, 640)]
        [TestCase(8, false, 640)]
        [TestCase(8, true, 640)]
        [TestCase(8, true, 30, 32)]
        [TestCase(8, true, 640, 32)]
        [Explicit("Copies the TK5 volumes and times an IPL plus 30 million slots with a number of 3705s. Long; needs the TK5 download and, with the ROS, the user's 3705 ROS file.")]
        public void Time_TK5_with_3705s(int controllers, bool withRos, int millionSlots, int runBehindMicroseconds = 0)
        {
            string rom = S370HostFiles.NoFile;
            if (withRos)
            {
                rom = Ros;
                if (!File.Exists(Path.Combine(RetroCorePaths.GetMachineRomsRoot("S370"), Ros))) Assert.Fail("The 3705 read-only storage file is missing.");
            }

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            System370Machine m = BootTk5(rom, controllers, runBehindMicroseconds);
            double bootSeconds = watch.Elapsed.TotalSeconds;
            long slots = millionSlots * 1_000_000L;
            for (long done = 0; done < slots; done += 10_000)
            {
                m.DrainConsoleInput();
                m.Run(10_000);
                if (((done + 10_000) % 20_000_000) == 0)
                {
                    TestContext.Progress.WriteLine(string.Format(CultureInfo.InvariantCulture, "PROGRESS {0}M slots: {1:F1} s, machine {2:F1} s, S/370 instructions {3:N0}",
                        (done + 10_000) / 1_000_000, watch.Elapsed.TotalSeconds, m.DeviceScheduler!.CurrentTime.Nanoseconds / 1e9, m.S370.TotalInstructionsExecuted));
                }
            }

            double seconds = watch.Elapsed.TotalSeconds;
            long machineNs = m.DeviceScheduler!.CurrentTime.Nanoseconds;
            long instructions3705 = 0;
            for (int i = 0; i < m.InstalledDevices.Count; i++)
            {
                if (m.InstalledDevices[i].Schedulable is RetroCore.Devices.S370.Comm3705.Ibm3705Controller c) instructions3705 += c.Cpu.TotalInstructionsExecuted;
            }

            double perController = controllers == 0 ? 0 : instructions3705 / (double)controllers / (machineNs / 1e9);
            TestContext.Out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "TIMING 3705s={0} ros={1} run-behind={8} us: boot {2:F1} s, total {3:F1} s, S/370 instructions {4:N0}, machine time {5:F3} s, 3705 instructions {6:N0} ({7:N0} per 3705 per machine second)",
                controllers, withRos, bootSeconds, seconds, m.S370.TotalInstructionsExecuted, machineNs / 1e9, instructions3705, perController, runBehindMicroseconds));
        }

        /// <summary>Boot TK5 to the start of TP and a little after, with this ROM field in every 3705, and write the logs with this prefix.</summary>
        private void RecordTp(string rom, string prefix)
        {
            string logFolder = Environment.GetEnvironmentVariable("TK5DIAG_LOG") ?? Path.GetTempPath();
            System370Machine m = BootTk5(rom);
            string hardcopy = Path.Combine(_folder, "hardcopy.log");

            // Run until TP has started and ended or has run on for a while; at most 3,000 million instructions.
            long tpSeenAt = -1;
            string stop = "instruction limit";
            try
            {
                for (long slice = 0; slice < 300_000; slice++)
                {
                    m.DrainConsoleInput();
                    m.Run(10_000);
                    _instructions += 10_000;
                    if ((slice % 2_000) != 1_999) continue;
                    string text = ReadShared(hardcopy);
                    if (tpSeenAt < 0 && text.Contains("IEF403I TP", StringComparison.Ordinal)) tpSeenAt = _instructions;
                    if (text.Contains("$HASP395 TP", StringComparison.Ordinal))
                    {
                        stop = "TP ended";
                        break;
                    }

                    if (tpSeenAt >= 0 && _instructions - tpSeenAt > 400_000_000)
                    {
                        stop = "TP ran 400 million instructions";
                        break;
                    }
                }

            }
            catch (Exception ex)
            {
                stop = "exception: " + ex.Message;
                throw;
            }
            finally
            {
                // The logs are written whatever ended the run.
                Note("STOP after " + _instructions + " instructions: " + stop);
                File.WriteAllText(Path.Combine(logFolder, prefix + "-io.log"), _io.ToString());
                File.WriteAllText(Path.Combine(logFolder, prefix + "-hardcopy.log"), ReadShared(hardcopy));
                File.WriteAllText(Path.Combine(logFolder, prefix + "-prt00f.txt"), ReadShared(Path.Combine(_folder, "prt00f.txt")));
                File.WriteAllText(Path.Combine(logFolder, prefix + "-prt00e.txt"), ReadShared(Path.Combine(_folder, "prt00e.txt")));
                TestContext.Out.WriteLine(stop + "; logs in " + logFolder);
            }
        }

        /// <summary>
        /// Boot TK5, wait until VTAM and TP are up, then connect a TN3270 client through the
        /// machine's shared server to VTAM's 3270 at 0C0 and to TCAM's 3270 at 3C0, and write what
        /// each screen shows and the I/O at those addresses. Screen text goes to the RetroCore
        /// screenshots folder for the S370; the logs to the TK5DIAG_LOG folder (or %TEMP%).
        /// </summary>
        [Test]
        [Explicit("Copies the TK5 volumes, IPLs MVS, waits for VTAM and TP, connects TN3270 clients to 0C0 and 3C0 and records their screens. Long; needs the TK5 download.")]
        public void Boot_TK5_and_connect_tn3270_clients_to_0C0_and_3C0()
        {
            string logFolder = Environment.GetEnvironmentVariable("TK5DIAG_LOG") ?? Path.GetTempPath();
            string shots = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Screenshots");
            Directory.CreateDirectory(shots);
            System370Machine m = BootTk5();
            string hardcopy = Path.Combine(_folder, "hardcopy.log");
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(m.CharacterDevices, 0);
            Assert.That(server.Start(), Is.True, "the shared server starts");
            Tk5Tn3270Client? vtam = null;
            Tk5Tn3270Client? tcam = null;
            string stop = "instruction limit";
            try
            {
                // Up: VTAM's IST020I and TP started, then 200 million instructions more for the
                // operator script; at most 4,000 million instructions.
                long upAt = -1;
                for (long slice = 0; slice < 400_000 && (upAt < 0 || _instructions - upAt < 200_000_000); slice++)
                {
                    RunSlice(m);
                    if (upAt >= 0 || (slice % 2_000) != 1_999) continue;
                    string text = ReadShared(hardcopy);
                    if (text.Contains("IST020I", StringComparison.Ordinal) && text.Contains("IEF403I TP", StringComparison.Ordinal)) upAt = _instructions;
                }

                if (upAt < 0)
                {
                    stop = "VTAM and TP not up";
                    Assert.Fail("VTAM (IST020I) and TP (IEF403I TP) were not both seen");
                }

                Note("CONNECT 0C0");
                _stepUntilStatus = true;
                vtam = new Tk5Tn3270Client("IBM-3278-2@0C0", server.Port);
                RunWithClient(m, vtam, 50_000_000);
                Note("SCREEN 0C0 50 million instructions after the connect, before any key:\n" + vtam.ScreenText());
                File.WriteAllText(Path.Combine(shots, "tk5-0C0-after-connect.txt"), vtam.ScreenText());

                // The operator presses ENTER on the empty screen: Attention with the Enter AID
                // (GA23-0061-2 page 1-61), as a person at the display would.
                Note("ENTER on 0C0: " + vtam.PressEnter());
                RunWithClient(m, vtam, 250_000_000);
                Note("QUEUE after 0C0: " + DumpCvtQueue(m));
                Note("SCREEN 0C0 after ENTER and 250 million instructions:\n" + vtam.ScreenText());
                File.WriteAllText(Path.Combine(shots, "tk5-0C0-after-enter.txt"), vtam.ScreenText());

                // TSO logon on the volume copies: user HERC01, then its password when TSO asks.
                Note("TYPE LOGON HERC01 on 0C0: " + vtam.TypeAndEnter("LOGON HERC01"));
                RunWithClient(m, vtam, 300_000_000);
                Note("SCREEN 0C0 after LOGON HERC01:\n" + vtam.ScreenText());
                File.WriteAllText(Path.Combine(shots, "tk5-0C0-after-logon.txt"), vtam.ScreenText());
                Note("TYPE password on 0C0: " + vtam.TypeAndEnter("CUL8TR"));
                RunWithClient(m, vtam, 300_000_000);
                Note("SCREEN 0C0 after the password:\n" + vtam.ScreenText());
                File.WriteAllText(Path.Combine(shots, "tk5-0C0-after-password.txt"), vtam.ScreenText());

                Note("CONNECT 3C0");
                _stepUntilStatus = true;
                tcam = new Tk5Tn3270Client("IBM-3278-2@3C0", server.Port);
                RunWithClient(m, tcam, 50_000_000);
                Note("SCREEN 3C0 50 million instructions after the connect, before any key:\n" + tcam.ScreenText());
                Note("ENTER on 3C0: " + tcam.PressEnter());
                RunWithClient(m, tcam, 250_000_000);
                Note("QUEUE after 3C0: " + DumpCvtQueue(m));
                Note("SCREEN 3C0 after ENTER and 250 million instructions:\n" + tcam.ScreenText());
                File.WriteAllText(Path.Combine(shots, "tk5-3C0-after-enter.txt"), tcam.ScreenText());
                stop = "done";
            }
            finally
            {
                vtam?.Dispose();
                tcam?.Dispose();
                server.Stop();
                Note("STOP after " + _instructions + " instructions: " + stop);
                File.WriteAllText(Path.Combine(logFolder, "tk5tn-io.log"), _io.ToString());
                File.WriteAllText(Path.Combine(logFolder, "tk5tn-hardcopy.log"), ReadShared(hardcopy));
                TestContext.Out.WriteLine(stop + "; logs in " + logFolder + "; screens in " + shots);
            }
        }

        /// <summary>Run one instruction and write it: address, PSW, bytes, assembler text and the registers it names.</summary>
        /// <param name="m">The machine.</param>
        private void TraceOne(System370Machine m)
        {
            S370Registers r = m.S370.Registers;
            uint ia = r.State.InstructionAddress & 0x00FFFFFFu;
            string text = "(wait)";
            if (!r.WaitState)
            {
                uint real = ia;
                if (!m.S370.TranslationActive || m.S370.Walk(ia, out real, out _) == S370ProgramInterruption.None)
                {
                    uint abs = Absolute(m, real);
                    ulong bytes = 0;
                    for (int b = 0; b < 6 && abs + b < (uint)m.MainStorage.Length; b++) bytes = (bytes << 8) | m.MainStorage[abs + b];
                    text = (bytes >> 16).ToString("X8") + " " + m.S370.Disassembler.Format(bytes);
                }
                else
                {
                    text = "(not translatable)";
                }
            }

            StringBuilder sb = new StringBuilder(160);
            sb.Append("T ").Append(ia.ToString("X6")).Append(' ').Append(r.Psw.ToString("X16")).Append(' ').Append(text).Append(" |");
            for (int g = 0; g < 16; g++) sb.Append(' ').Append(r.GetGeneral(g).ToString("X8"));
            Note(sb.ToString());
            if ((_instructions % 10_000) == 0) m.DrainConsoleInput();
            m.Run(1);
            _instructions++;
            _traceLeft--;
            if (_traceLeft == 0) Note("QUEUE at trace end: " + DumpCvtQueue(m));
        }

        /// <summary>
        /// The queue IOS adds a block to when it takes the unsolicited Device End (the trace shows a
        /// compare and swap on the word at CVT+X'264', with the old head stored at +4 of the new
        /// block): the anchor and each block's first 40 bytes, at most 8 blocks.
        /// </summary>
        /// <param name="m">The machine.</param>
        /// <returns>The dump.</returns>
        private static string DumpCvtQueue(System370Machine m)
        {
            uint cvt = Read32(m, Absolute(m, 16)) & 0x00FFFFFFu;
            uint at = Read32(m, cvt + 0x264) & 0x00FFFFFFu;
            StringBuilder sb = new StringBuilder();
            sb.Append("CVT ").Append(cvt.ToString("X6")).Append(" anchor ").Append(at.ToString("X6"));
            for (int k = 0; k < 8 && at != 0 && at + 40 <= (uint)m.MainStorage.Length; k++)
            {
                sb.Append('\n').Append("  block ").Append(at.ToString("X6")).Append(':');
                for (int b = 0; b < 40; b++) sb.Append(b % 4 == 0 ? " " : string.Empty).Append(m.MainStorage[at + b].ToString("X2"));
                at = Read32(m, at + 4) & 0x00FFFFFFu;
            }

            return sb.ToString();
        }

        /// <summary>One slice of the machine: console input taken, 10,000 instructions.</summary>
        /// <param name="m">The machine.</param>
        private void RunSlice(System370Machine m)
        {
            m.DrainConsoleInput();
            m.Run(10_000);
            _instructions += 10_000;
        }

        /// <summary>Run the machine for a number of instructions, applying what the client received between slices.</summary>
        /// <param name="m">The machine.</param>
        /// <param name="client">The client.</param>
        /// <param name="instructions">Instructions to run.</param>
        private void RunWithClient(System370Machine m, Tk5Tn3270Client client, long instructions)
        {
            long end = _instructions + instructions;
            while (_instructions < end)
            {
                if (_traceLeft > 0)
                {
                    TraceOne(m);
                    continue;
                }

                if (_stepUntilStatus)
                {
                    if ((_instructions % 10_000) == 0)
                    {
                        m.DrainConsoleInput();
                        client.ApplyReceived();
                    }

                    m.Run(1);
                    _instructions++;
                    continue;
                }

                RunSlice(m);
                int records = client.ApplyReceived();
                if (records > 0) Note("CLIENT " + client.TerminalType + " took " + records + " record(s)");
            }
        }

        /// <summary>
        /// Copy the TK5 volumes into the test folder, configure every device of TK5's
        /// configuration, answer IEA101A and IEA305A as TK5's IPL script does, and IPL.
        /// </summary>
        /// <param name="rom">The 3705 read-only storage file, or none.</param>
        /// <param name="controllers">How many 3705s at 660 onwards.</param>
        /// <param name="runBehindMicroseconds">The coprocessor-run-behind setting.</param>
        /// <param name="ncpHle">True for the NCP high-level emulation in the 3705s.</param>
        /// <param name="speed">The instructions-per-second setting: a number, or full.</param>
        /// <returns>The machine, IPL complete.</returns>
        private System370Machine BootTk5(string rom = S370HostFiles.NoFile, int controllers = 8, int runBehindMicroseconds = 0, bool ncpHle = false, string speed = "1000000")
        {
            string dasd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd");
            if (!File.Exists(Path.Combine(dasd, "tk5res.390"))) Assert.Fail("The TK5 volumes are not in " + dasd);

            // The addresses of TK5's conf/tk5.cnf and conf/tk5_default.cnf.
            List<string> args = new List<string>
            {
                "--instructions-per-second=" + speed,
                "--ipl-device=390",
                "--extension-all=true",
                "--host-tcpip=problem",
                "--coprocessor-run-behind=" + runBehindMicroseconds.ToString(CultureInfo.InvariantCulture),
                "--device1=3390:390:" + CopyVolume(dasd, "tk5res.390"),
                "--device2=3390:391:" + CopyVolume(dasd, "tk5cat.391"),
                "--device3=3350-3830:248:" + CopyVolume(dasd, "page00.248"),
                "--device4=3350-3830:249:" + CopyVolume(dasd, "spool0.249"),
                "--device5=3390:290:" + CopyVolume(dasd, "work01.290"),
                "--device6=3390:291:" + CopyVolume(dasd, "work02.291"),
                "--device7=3390:292:" + CopyVolume(dasd, "work03.292"),
                "--device8=3390:293:" + CopyVolume(dasd, "work04.293"),
                "--device9=3390:298:" + CopyVolume(dasd, "tk5001.298"),
                "--device10=3390:299:" + CopyVolume(dasd, "tk5002.299"),
                "--device11=3380:380:" + CopyVolume(dasd, "int001.380"),
                "--device12=3390:190:" + CopyVolume(dasd, "tso001.190"),
                "--device13=3390:191:" + CopyVolume(dasd, "tso002.191"),
                "--device14=3390:192:" + CopyVolume(dasd, "tso003.192"),
                "--device15=1403:30E:" + Path.Combine(_folder, "hardcopy.log"),
                "--device16=1403:00E:" + Path.Combine(_folder, "prt00e.txt"),
                "--device17=1403:00F:" + Path.Combine(_folder, "prt00f.txt"),
                "--device18=3505:00C:*",
                "--device19=3525:00D:" + Path.Combine(_folder, "pch00d.txt"),
            };
            // The tape at 480 and the VTAM local 3270s at 0C0-0C6 with the 3287 at 0C7, as in the
            // TK5 configuration, so VTAM's local major node L3274 and the operator script find them.
            args.Add("--device20=3420:480");
            int n = 21;
            for (int i = 0; i < 7; i++) args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=3270:0C" + i.ToString(CultureInfo.InvariantCulture));
            args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=3287:0C7:" + Path.Combine(_folder, "prt0c7.txt"));
            for (int i = 0; i < 8; i++) args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=3270:3C" + i.ToString(CultureInfo.InvariantCulture) + ":shared:2:127.0.0.1:TCAM");
            for (int i = 0; i < controllers; i++)
            {
                string entry = "3705:66" + i.ToString(CultureInfo.InvariantCulture) + ":II:128:" + rom;
                if (ncpHle) entry = "3705:66" + i.ToString(CultureInfo.InvariantCulture) + ":II:128:*:*:ncp-hle:" + Tk5Ncps[i];
                args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=" + entry);
            }

            args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=2703:670:bsc:4");
            args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=2703:680:tty:4");
            args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=2703:688:2741c:4");
            args.Add("--device" + (n++).ToString(CultureInfo.InvariantCulture) + "=2703:68C:2741e:4");

            System370Machine m = new System370Machine();
            _machine = m;
            m.ConfigureFromArgs(args.ToArray());
            for (int i = 0; i < m.InstalledDevices.Count; i++) Note("device " + m.InstalledDevices[i].Entry.AddressText + " " + m.InstalledDevices[i].Entry.TypeName + " " + m.InstalledDevices[i].Device.GetType().Name);

            // TK5's answer to IEA101A and IEA305A (scripts/ipl.rc): an empty line.
            m.InitializeActivity();
            IMachineConsole? cons = m.CharacterDevices.FindDevice("3215-009");
            if (cons == null) Assert.Fail("no console 3215-009");
            m.AutoReplies.Add(cons!, "IEA101A", string.Empty, always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
            m.AutoReplies.Add(cons!, "IEA305A", string.Empty, always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
            m.S370.Channels = new CommLoggingChannels(this, m.Channels);
            for (int i = 0; i < m.InstalledDevices.Count; i++)
            {
                if (m.InstalledDevices[i].Device is not RetroCore.Devices.S370.Comm3705.NcpHle.NcpHleController hle) continue;
                string at = m.InstalledDevices[i].Entry.AddressText;
                hle.Network.Traced += line => Note("NCP " + at + " " + line);
            }

            m.PressLoadKey();
            long slots = 0;
            while (m.LoadIndicator && m.LoadFailure == null && slots < 10_000_000)
            {
                m.Run(1);
                slots++;
            }

            if (m.LoadIndicator) Assert.Fail("IPL did not complete: " + m.LoadFailure);
            return m;
        }

        /// <summary>
        /// The NCP values of TK5's conf/tk5_default.cnf for 660-667, in the order of the entry
        /// (local and remote load module names, subareas, IDNUM, units): 660 N07/N08 in subareas 7
        /// and 8 with the defaults of that configuration (IDNUM 00017), 661-663 as configured there.
        /// TCAM's 664-667 have the same subareas with T07/T08 and so on.
        /// </summary>
        private static readonly string[] Tk5Ncps =
        {
            "N07:N08:7:8:00017:4", "N10:N11:10:11:00018:4", "N12:N13:12:13:00019:4", "N14:N15:14:15:0001A:4",
            "T07:T08:7:8:00017:4", "T10:T11:10:11:00018:4", "T12:T13:12:13:00019:4", "T14:T15:14:15:0001A:4",
        };

        /// <summary>
        /// Boot TK5 with the NCP high-level emulation on 660-667 (plan s370-3705-2703-plan.md and
        /// the README of RetroCore.Devices.S370.Comm3705): wait for VTAM and TP and TCAM's
        /// activation of T07, then connect a TN3270 client to the first display of the switched
        /// 3274 behind 660 and record what it shows. Fails when VTAM gives an IST error message for
        /// an NCP, when T07's activation does not complete, or when the screen stays empty. Screens
        /// go to the RetroCore screenshots folder for the S370; the logs to TK5DIAG_LOG (or %TEMP%).
        /// </summary>
        [Test]
        [Explicit("Copies the TK5 volumes, IPLs MVS with the NCP high-level emulation on 660-667, and connects a TN3270 client to a 3705 terminal. Long; needs the TK5 download.")]
        public void Boot_TK5_with_the_NCP_high_level_emulation() => RunTk5WithNcpHle(null, "tk5-ncphle-660-02");

        /// <summary>
        /// The same with the operator's console commands only (no disk change): T3278S11, the LU of
        /// the switched 3274 (TK5's P3278S1, IDNUM 00017), is made inactive and active again with
        /// LOGMODE=MHP32782 (TK5's mode table: "SNA LU2 3278-2 TESTED FOR USE WITH MVS 3.8J TSO",
        /// without the extended data stream bit that TK5's start-up mode MHP3278E has).
        /// </summary>
        [Test]
        [Explicit("Copies the TK5 volumes, IPLs MVS with the NCP high-level emulation, changes T3278S11's logmode by console command, and logs on to TSO through the 3705. Long; needs the TK5 download.")]
        public void Boot_TK5_with_the_NCP_high_level_emulation_and_logmode_MHP32782() => RunTk5WithNcpHle("MHP32782", "tk5-ncphle-mhp32782-660-02");

        private void RunTk5WithNcpHle(string? logmode, string screenPrefix)
        {
            string logFolder = Environment.GetEnvironmentVariable("TK5DIAG_LOG") ?? Path.GetTempPath();
            string shots = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Screenshots");
            Directory.CreateDirectory(shots);
            System370Machine m = BootTk5(ncpHle: true);
            if (logmode != null)
            {
                // The operator, once TCAM's last 3705 is active: T3278S11 inactive, then active
                // again with the logmode named (VTAM operator commands; nothing on the disks changes).
                IMachineConsole cons = m.CharacterDevices.FindDevice("3215-009")!;
                m.AutoReplies.Add(cons, "IED382I T14", "V NET,INACT,ID=T3278S11", always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
                m.AutoReplies.Add(cons, "T3278S11 NODE NOW INACTIVE", "V NET,ACT,ID=T3278S11,LOGON=SNASOL,LOGMODE=" + logmode, always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
            }

            string hardcopy = Path.Combine(_folder, "hardcopy.log");
            TelnetPortSelectorServer server = new TelnetPortSelectorServer(m.CharacterDevices, 0);
            Assert.That(server.Start(), Is.True, "the shared server starts");
            Tk5Tn3270Client? client = null;
            string stop = "instruction limit";
            string text = string.Empty;
            try
            {
                // Up: VTAM's IST020I, TP started and T07's activation answered (or 600 million
                // instructions after TP), then 100 million more; at most 4,000 million instructions.
                long upAt = -1;
                long tpAt = -1;
                for (long slice = 0; slice < 400_000 && (upAt < 0 || _instructions - upAt < 100_000_000); slice++)
                {
                    RunSlice(m);
                    if (upAt >= 0 || (slice % 2_000) != 1_999) continue;
                    text = ReadShared(hardcopy);
                    if (tpAt < 0 && text.Contains("IEF403I TP", StringComparison.Ordinal)) tpAt = _instructions;
                    bool t07 = text.Contains("IED382I T07", StringComparison.Ordinal) || text.Contains("IED416I", StringComparison.Ordinal);
                    if (text.Contains("IST020I", StringComparison.Ordinal) && tpAt >= 0 && (t07 || _instructions - tpAt > 600_000_000)) upAt = _instructions;
                }

                text = ReadShared(hardcopy);
                File.WriteAllText(Path.Combine(logFolder, "tk5hle-hardcopy-before-client.log"), text);
                if (upAt < 0)
                {
                    stop = "VTAM and TP not up";
                    Assert.Fail("VTAM (IST020I) and TP (IEF403I TP) were not both seen");
                }

                // VTAM: no message that an NCP major node failed or could not be activated. The
                // leased PUs N07P3, N10P3, ... of TK5's definitions have nobody on their lines here
                // and may say so (IST604I for them, BUGS.md); the NCPs themselves may not.
                string[] ncps = { "N07", "N08", "N10", "N11", "N12", "N13", "N14", "N15" };
                string[] lines = text.Split('\n');
                for (int l = 0; l < lines.Length; l++)
                {
                    for (int k = 0; k < ncps.Length; k++)
                    {
                        bool failed = lines[l].Contains("IST619I", StringComparison.Ordinal)
                            || ((lines[l].Contains("IST606I", StringComparison.Ordinal) || lines[l].Contains("IST604I", StringComparison.Ordinal)
                                || lines[l].Contains("IST602I", StringComparison.Ordinal) || lines[l].Contains("IST608I", StringComparison.Ordinal))
                                && lines[l].Contains("ID= " + ncps[k] + " ", StringComparison.Ordinal))
                            || (lines[l].Contains("IST631I", StringComparison.Ordinal) && lines[l].Contains(" " + ncps[k] + "L", StringComparison.Ordinal));
                        Assert.That(failed, Is.False, "VTAM failed an NCP: " + lines[l]);
                    }
                }

                Assert.That(text, Does.Contain("IED382I T07      ACTIVATE COMPLETE"), "TCAM's F TP,ACTIV=T07 completes");

                // A person switches on a display of the switched 3274 behind 660: a TN3270 client
                // connects to the group of its displays through the shared server, and the 3274 dials in.
                Note("CONNECT NCP660");
                client = new Tk5Tn3270Client("IBM-3278-2@NCP660", server.Port);
                RunWithClient(m, client, 300_000_000);
                string screen = client.ScreenText();
                Note("SCREEN 660-02 300 million instructions after the connect:\n" + screen);
                File.WriteAllText(Path.Combine(shots, screenPrefix + "-after-connect.txt"), screen);
                Assert.That(screen, Does.Contain("logon"), "the logon screen through the 3705 terminal");

                // TSO logon through it, as on 0C0: user HERC01, then its password when TSO asks.
                Note("TYPE LOGON HERC01 on 660-02: " + client.TypeAndEnter("LOGON HERC01"));
                RunWithClient(m, client, 300_000_000);
                Note("SCREEN 660-02 after LOGON HERC01:\n" + client.ScreenText());
                File.WriteAllText(Path.Combine(shots, screenPrefix + "-after-logon.txt"), client.ScreenText());
                Note("TYPE password on 660-02: " + client.TypeAndEnter("CUL8TR"));
                RunWithClient(m, client, 300_000_000);
                Note("SCREEN 660-02 after the password:\n" + client.ScreenText());
                File.WriteAllText(Path.Combine(shots, screenPrefix + "-after-password.txt"), client.ScreenText());
                Assert.That(client.ScreenText(), Does.Contain("Welcome to the TSO system"), "TSO logon through the 3705 reaches TK5's TSO welcome");
                stop = "done";
            }
            finally
            {
                client?.Dispose();
                server.Stop();
                Note("STOP after " + _instructions + " instructions: " + stop);
                File.WriteAllText(Path.Combine(logFolder, "tk5hle-io.log"), _io.ToString());
                File.WriteAllText(Path.Combine(logFolder, "tk5hle-hardcopy.log"), ReadShared(hardcopy));
                TestContext.Out.WriteLine(stop + "; logs in " + logFolder + "; screens in " + shots);
            }
        }

        /// <summary>Copy a volume into the test folder.</summary>
        private string CopyVolume(string dasd, string name)
        {
            string copy = Path.Combine(_folder, name);
            File.Copy(Path.Combine(dasd, name), copy);
            return copy;
        }

        /// <summary>A file another writer has open, read whole.</summary>
        private static string ReadShared(string path)
        {
            if (!File.Exists(path)) return string.Empty;
            using FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using StreamReader r = new StreamReader(s);
            return r.ReadToEnd();
        }

        /// <summary>Whether an address is one this run watches: 0C0-0C7, 3C0-3C7 and 660-68F.</summary>
        private static bool Watched(ushort a) => (a >= 0x0C0 && a <= 0x0C7) || (a >= 0x3C0 && a <= 0x3C7) || (a >= 0x660 && a <= 0x68F);

        /// <summary>A real address made absolute with the prefix (GA22-7000-4 page 32).</summary>
        private static uint Absolute(System370Machine m, uint real)
        {
            uint prefix = m.S370.Prefix;
            if (real < 4096) return real + prefix;
            if (real >= prefix && real < prefix + 4096) return real - prefix;
            return real;
        }

        private static uint Read32(System370Machine m, uint a) => ((uint)m.MainStorage[a] << 24) | ((uint)m.MainStorage[a + 1] << 16) | ((uint)m.MainStorage[a + 2] << 8) | m.MainStorage[a + 3];

        /// <summary>One line in the I/O log.</summary>
        private void Note(string text)
        {
            if (++_ioLines > MaxLogLines) return;
            _io.Append('[').Append(_instructions.ToString(CultureInfo.InvariantCulture)).Append("] ").Append(text).Append('\n');
        }

        /// <summary>The CCW chain the CAW names (data chaining and command chaining followed, TIC followed forward).</summary>
        private string DecodeChain()
        {
            System370Machine m = _machine!;
            uint at = Read32(m, Absolute(m, 72)) & 0x00FFFFF8u;
            StringBuilder sb = new StringBuilder();
            for (int k = 0; k < MaxChainCcws && at + 8 <= (uint)m.MainStorage.Length; k++)
            {
                byte cmd = m.MainStorage[at];
                uint data = Read32(m, at) & 0x00FFFFFFu;
                byte flags = m.MainStorage[at + 4];
                int count = (m.MainStorage[at + 6] << 8) | m.MainStorage[at + 7];
                sb.Append(" [").Append(cmd.ToString("X2")).Append(' ').Append(data.ToString("X6")).Append(" fl ").Append(flags.ToString("X2")).Append(" n ").Append(count);
                if ((cmd & 0x0F) != 0x08 && (cmd & 3) == 1 && count > 0)
                {
                    sb.Append(" out ");
                    for (int b = 0; b < Math.Min(count, 12) && data + b < (uint)m.MainStorage.Length; b++) sb.Append(m.MainStorage[data + b].ToString("X2"));
                }

                sb.Append(']');
                if ((cmd & 0x0F) == 0x08)
                {
                    // TIC, forward or back; the CCW count limit ends a loop.
                    at = data & 0x00FFFFF8u;
                    continue;
                }

                if ((flags & 0xC0) == 0) break;
                at += 8;
            }

            return sb.ToString();
        }

        /// <summary>
        /// A TN3270 client for the test (RFC 1576 section 4, client side): answers the server's
        /// options, gives its terminal type, and applies every outbound record to RetroIO's
        /// <see cref="Display3270"/> model, the screen a real client would show. The socket is read
        /// on a thread of its own; the records are applied on the test thread.
        /// </summary>
        private sealed class Tk5Tn3270Client : IDisposable
        {
            private const byte Iac = 255;
            private const byte Will = 251;
            private const byte Wont = 252;
            private const byte Do = 253;
            private const byte Dont = 254;
            private const byte Sb = 250;
            private const byte Se = 240;
            private const byte Eor = 239;
            private const byte TerminalTypeOption = 24;

            private readonly TcpClient _tcp;
            private readonly NetworkStream _stream;
            private readonly Thread _reader;
            private readonly ConcurrentQueue<byte[]> _records = new ConcurrentQueue<byte[]>();
            private readonly object _writeLock = new object();
            private readonly Display3270 _screen = new Display3270(24, 80, 24, 80);
            private volatile bool _closed;

            /// <summary>Connect and start reading.</summary>
            /// <param name="terminalType">The terminal type to give, with its @address.</param>
            /// <param name="port">The shared server's port on loopback.</param>
            public Tk5Tn3270Client(string terminalType, int port)
            {
                TerminalType = terminalType;
                _screen.InboundRecord += OnInbound;
                _tcp = new TcpClient("127.0.0.1", port);
                _stream = _tcp.GetStream();
                _reader = new Thread(ReadLoop) { IsBackground = true, Name = "tk5 tn3270 client" };
                _reader.Start();
            }

            /// <summary>The terminal type this client gives.</summary>
            public string TerminalType { get; }

            /// <summary>The screen model.</summary>
            public Display3270 Screen => _screen;

            /// <summary>Apply the records received so far to the screen.</summary>
            /// <returns>The number applied.</returns>
            public int ApplyReceived()
            {
                int n = 0;
                while (_records.TryDequeue(out byte[]? r))
                {
                    _screen.ProcessOutbound(r);
                    n++;
                }

                return n;
            }

            /// <summary>The operator presses ENTER: the screen model sends the inbound record (AID, cursor, modified fields).</summary>
            /// <returns>Whether the keyboard took the key.</returns>
            public bool PressEnter() => _screen.Attention(Aid.Enter);

            /// <summary>The operator types text at the cursor, then presses ENTER.</summary>
            /// <param name="text">The text.</param>
            /// <returns>Whether the keyboard took the ENTER.</returns>
            public bool TypeAndEnter(string text)
            {
                _screen.Paste(text.AsSpan());
                return _screen.Attention(Aid.Enter);
            }

            /// <summary>The screen as text: one line per row, a field attribute and a null as a space.</summary>
            /// <returns>The text.</returns>
            public string ScreenText()
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < _screen.Size; i++)
                {
                    if (i > 0 && i % _screen.Columns == 0) sb.Append('\n');
                    byte b = _screen.GetByte(i);
                    sb.Append(_screen.IsFieldAttribute(i) || b == 0 ? ' ' : _screen.CodePage.ToUnicode(b));
                }

                sb.Append('\n').Append("cursor ").Append(_screen.CursorAddress.ToString(CultureInfo.InvariantCulture)).Append(" lock ").Append(_screen.Lock.ToString()).Append('\n');
                return sb.ToString();
            }

            /// <inheritdoc />
            public void Dispose()
            {
                _closed = true;
                _tcp.Close();
                _reader.Join(2000);
            }

            /// <summary>An inbound record from the screen model goes to the server with IAC doubled and IAC EOR.</summary>
            /// <param name="record">The record.</param>
            private void OnInbound(ReadOnlySpan<byte> record)
            {
                List<byte> o = new List<byte>(record.Length + 4);
                for (int i = 0; i < record.Length; i++)
                {
                    o.Add(record[i]);
                    if (record[i] == Iac) o.Add(Iac);
                }

                o.Add(Iac);
                o.Add(Eor);
                Send(o.ToArray());
            }

            private void Send(byte[] bytes)
            {
                lock (_writeLock) _stream.Write(bytes, 0, bytes.Length);
            }

            /// <summary>The telnet layer: options answered yes, terminal type given, records cut at IAC EOR.</summary>
            private void ReadLoop()
            {
                byte[] buf = new byte[8192];
                List<byte> record = new List<byte>();
                List<byte> sub = new List<byte>();
                int state = 0;   // 0 data, 1 after IAC, 2 option verb, 3 in SB, 4 IAC in SB
                byte verb = 0;
                try
                {
                    while (!_closed)
                    {
                        int n = _stream.Read(buf, 0, buf.Length);
                        if (n <= 0) return;
                        for (int i = 0; i < n; i++)
                        {
                            byte b = buf[i];
                            switch (state)
                            {
                                case 0:
                                    if (b == Iac) state = 1;
                                    else record.Add(b);
                                    break;
                                case 1:
                                    if (b == Iac) { record.Add(Iac); state = 0; }
                                    else if (b == Eor) { _records.Enqueue(record.ToArray()); record.Clear(); state = 0; }
                                    else if (b == Sb) { sub.Clear(); state = 3; }
                                    else if (b == Do || b == Dont || b == Will || b == Wont) { verb = b; state = 2; }
                                    else state = 0;
                                    break;
                                case 2:
                                    byte answer = verb == Do ? Will : verb == Will ? Do : verb == Dont ? Wont : Dont;
                                    Send(new byte[] { Iac, answer, b });
                                    state = 0;
                                    break;
                                case 3:
                                    if (b == Iac) state = 4;
                                    else sub.Add(b);
                                    break;
                                case 4:
                                    if (b == Se)
                                    {
                                        if (sub.Count >= 2 && sub[0] == TerminalTypeOption && sub[1] == 1) SendTerminalType();
                                        state = 0;
                                    }
                                    else { sub.Add(b); state = 3; }
                                    break;
                            }
                        }
                    }
                }
                catch (IOException)
                {
                    // The test closed the socket.
                }
                catch (ObjectDisposedException)
                {
                    // The test closed the socket.
                }
            }

            private void SendTerminalType()
            {
                List<byte> o = new List<byte> { Iac, Sb, TerminalTypeOption, 0 };
                o.AddRange(Encoding.ASCII.GetBytes(TerminalType));
                o.Add(Iac);
                o.Add(Se);
                Send(o.ToArray());
            }
        }

        /// <summary>Passes every channel call on, and logs the ones at the watched addresses.</summary>
        private sealed class CommLoggingChannels : IS370Channels, IS370ChannelPrefixing
        {
            private readonly S370Tk5TpLinesTests _owner;
            private readonly RetroCore.Buses.S370Channel.S370ChannelSubsystem _inner;

            public CommLoggingChannels(S370Tk5TpLinesTests owner, RetroCore.Buses.S370Channel.S370ChannelSubsystem inner)
            {
                _owner = owner;
                _inner = inner;
            }

            public void PrefixChanged(uint prefix) => _inner.PrefixChanged(prefix);

            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                bool taken = _inner.TryTakeInterruption(enabledChannels, out ioAddress, out csw);
                if (taken && Watched(ioAddress)) _owner.Note("INT " + ioAddress.ToString("X3") + " CSW " + csw.ToString("X16"));
                if (taken && (ioAddress == 0x0C0 || ioAddress == 0x3C0) && csw == 0x0000000004000000UL && _owner._stepUntilStatus)
                {
                    _owner._traceLeft = TraceSteps;
                    _owner._stepUntilStatus = false;
                }
                return taken;
            }

            public int StartIo(ushort ioAddress, bool fastRelease)
            {
                string chain = Watched(ioAddress) ? _owner.DecodeChain() : string.Empty;
                int cc = _inner.StartIo(ioAddress, fastRelease);
                if (Watched(ioAddress)) _owner.Note((fastRelease ? "SIOF " : "SIO ") + ioAddress.ToString("X3") + " cc" + cc + chain);
                return cc;
            }

            public int TestIo(ushort ioAddress, bool clear)
            {
                int cc = _inner.TestIo(ioAddress, clear);
                if (Watched(ioAddress)) _owner.Note((clear ? "CLRIO " : "TIO ") + ioAddress.ToString("X3") + " cc" + cc);
                return cc;
            }

            public int HaltIo(ushort ioAddress, bool deviceOnly)
            {
                int cc = _inner.HaltIo(ioAddress, deviceOnly);
                if (Watched(ioAddress)) _owner.Note((deviceOnly ? "HDV " : "HIO ") + ioAddress.ToString("X3") + " cc" + cc);
                return cc;
            }

            public int TestChannel(int channel) => _inner.TestChannel(channel);

            public int StoreChannelId(int channel) => _inner.StoreChannelId(channel);
        }
    }
}
