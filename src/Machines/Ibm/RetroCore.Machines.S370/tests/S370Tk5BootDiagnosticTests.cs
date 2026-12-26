//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Common;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.Console;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// A measuring run of the TK5 MVS 3.8J IPL: what the machine does, step by step. Writes a
    /// log of every I/O instruction (with its CCW chain decoded), every I/O interruption (with
    /// its CSW), every interruption seen through the old-PSW slots, every SVC, the console
    /// output, and a ring of the last instructions with registers. Not a pass/fail test of the
    /// boot; it fails only when the TK5 download is missing.
    /// </summary>
    [TestFixture]
    public class S370Tk5BootDiagnosticTests
    {
        /// <summary>Instructions kept in the ring.</summary>
        private const int RingSize = 256;

        /// <summary>Most log lines written (the rest are counted, not written).</summary>
        private const int MaxLogLines = 400_000;

        /// <summary>Most CCWs decoded per SIO (a paging chain writes many records).</summary>
        private const int MaxChainCcws = 96;

        /// <summary>Unit-check chains logged again in full at their interruption (the rest only counted).</summary>
        private const int MaxUnitChecksLogged = 12;

        /// <summary>Folder in %TEMP% for the volume copy, deleted after the test.</summary>
        private string _folder = string.Empty;

        /// <summary>The log.</summary>
        private StreamWriter? _log;

        /// <summary>Log lines written so far.</summary>
        private int _logLines;

        /// <summary>Text the console printed, in order.</summary>
        private readonly StringBuilder _console = new StringBuilder();

        /// <summary>The machine under measurement.</summary>
        private System370Machine? _machine;

        /// <summary>Instruction count, for log lines.</summary>
        private long _step;

        /// <summary>Per device address: the decoded chain of its last SIO, logged again when it ends in unit check.</summary>
        private readonly Dictionary<ushort, string> _lastChain = new Dictionary<ushort, string>();

        /// <summary>Per device address: where its last SIO's Sense (first CCW 04) puts the bytes, and how many.</summary>
        private readonly Dictionary<ushort, uint> _senseAt = new Dictionary<ushort, uint>();

        /// <summary>Byte count of the Sense in <see cref="_senseAt"/>.</summary>
        private readonly Dictionary<ushort, int> _senseCount = new Dictionary<ushort, int>();

        /// <summary>Unit checks seen so far.</summary>
        private int _unitChecks;

        /// <summary>The logger destinations before the test.</summary>
        private Logger.LogDestination _destinationBefore;

        /// <summary>The logger level before the test.</summary>
        private Logger.LogLevel _levelBefore;

        [SetUp]
        public void SetUp()
        {
            _destinationBefore = Logger.GetDestination();
            _levelBefore = Logger.GetLogLevel();
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-tk5diag-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            S370Log.Set(S370LogCategory.All, false);
            Logger.SetDestination(_destinationBefore);
            Logger.SetLogLevel(_levelBefore);
            _machine?.Dispose();
            _machine = null;
            _log?.Dispose();
            _log = null;
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // An image still open after a failed test; NUnit reports the failure itself.
            }
        }

        [Test]
        [Explicit("Copies the TK5 system volume, IPLs it and logs everything the machine does; needs the TK5 download. Log path: TK5DIAG_LOG folder or %TEMP%.")]
        public void Measure_TK5_IPL_only_the_system_volume() => MeasureIpl(false, 20_000_000, null);

        [Test]
        [Explicit("As above, and answers IEA101A and IEA305A with an empty line (TK5's default reply, scripts/ipl.rc) through the shared console auto-reply on 3215-009.")]
        public void Measure_TK5_IPL_answering_IEA101A() => MeasureIpl(false, 60_000_000, string.Empty);

        [Test]
        [Explicit("Same as the other test, with TK5's paging, spool, catalog and work volumes attached as tk5.cnf has them.")]
        public void Measure_TK5_IPL_with_the_tk5_cnf_volumes() => MeasureIpl(true, 300_000_000, string.Empty);

        [Test]
        [Explicit("As the tk5.cnf volumes run, with the general instruction extension on and the s370.log parts machine,cpu,dasd,console written to a second file.")]
        public void Measure_TK5_IPL_with_the_general_instruction_extension() =>
            MeasureIpl(true, 600_000_000, string.Empty, "-general", "--extension-general=true");

        [Test]
        [Explicit("As the tk5.cnf volumes run, with what conf/tk5_updates/03 of TK5 turns on and this machine has: all instruction extension groups and the host TCP/IP instruction in problem state.")]
        public void Measure_TK5_IPL_with_all_the_tk5_updates_facilities() =>
            MeasureIpl(true, 600_000_000, string.Empty, "-all-ext", "--extension-all=true", "--host-tcpip=problem");

        /// <summary>Run the IPL with the logging on.</summary>
        /// <param name="allVolumes">Attach the other TK5 volumes too.</param>
        /// <param name="limit">Most instructions to run.</param>
        /// <param name="reply">The reply to IEA101A and IEA305A, given to the shared console auto-reply (the path of the console.auto-reply command; TK5 answers both prompts the same way, scripts/ipl.rc); null = no rules, nobody answers.</param>
        /// <param name="tag">Added to the log file names, so runs with other settings keep their own logs.</param>
        /// <param name="settings">More machine settings, such as <c>--extension-general=true</c>; when any is given the
        /// s370.log parts machine, cpu, dasd and console are written to a file beside the log.</param>
        private void MeasureIpl(bool allVolumes, long limit, string? reply, string tag = "", params string[] settings)
        {
            string dasd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd");
            if (!File.Exists(Path.Combine(dasd, "tk5res.390"))) Assert.Fail("The TK5 volume is not in " + dasd);

            string logFolder = Environment.GetEnvironmentVariable("TK5DIAG_LOG") ?? Path.GetTempPath();
            string logPath = Path.Combine(logFolder, (allVolumes ? "tk5diag-all" : "tk5diag-res") + (reply == null ? string.Empty : "-reply") + tag + ".log");
            _log = new StreamWriter(logPath, false, Encoding.UTF8);
            TestContext.Out.WriteLine("Log: " + logPath);

            // tk5.cnf / tk5_default.cnf addresses (s370-tk5-requirements.md).
            List<string> args = new List<string>();
            args.Add("--instructions-per-second=1000000");
            args.Add("--ipl-device=390");
            args.Add("--device1=3390:390:" + CopyVolume(dasd, "tk5res.390"));
            if (allVolumes)
            {
                args.Add("--device2=3390:391:" + CopyVolume(dasd, "tk5cat.391"));
                // tk5.cnf: "0248 3350 ... cu=3830" - the 3350s hang on a 3830.
                args.Add("--device3=3350-3830:248:" + CopyVolume(dasd, "page00.248"));
                args.Add("--device4=3350-3830:249:" + CopyVolume(dasd, "spool0.249"));
                args.Add("--device5=3390:290:" + CopyVolume(dasd, "work01.290"));
                args.Add("--device6=3390:291:" + CopyVolume(dasd, "work02.291"));
                args.Add("--device7=3390:292:" + CopyVolume(dasd, "work03.292"));
                args.Add("--device8=3390:293:" + CopyVolume(dasd, "work04.293"));
                args.Add("--device9=3390:298:" + CopyVolume(dasd, "tk5001.298"));
                args.Add("--device10=3390:299:" + CopyVolume(dasd, "tk5002.299"));
                args.Add("--device11=3380:380:" + CopyVolume(dasd, "int001.380"));
                args.Add("--device12=3390:190:" + CopyVolume(dasd, "tso001.190"));
                args.Add("--device13=3390:191:" + CopyVolume(dasd, "tso002.191"));
                args.Add("--device14=3390:192:" + CopyVolume(dasd, "tso003.192"));

                // The hardcopy log. SYS1.PARMLIB(IEASYS00) on TK5RES has HARDCPY=(30E,ALL,CMDS);
                // SYS1.SYSGEN.CNTL(IOGEN) generates 30E as a 1403 model 2 and as the output-only
                // console CONSOLE SECONS=O-30E; tk5.cnf attaches "030E 1403 log/hardcopy.log".
                // Without it MVS says IEA153I HARDCPY CONSOLE UNAVAILABLE and asks IEA355A.
                args.Add("--device15=1403:30E:" + Path.Combine(_folder, "hardcopy.log"));
            }

            for (int i = 0; i < settings.Length; i++) args.Add(settings[i]);
            if (settings.Length > 0)
            {
                // The same switches as the command "s370.log machine,cpu,dasd,console on"; TearDown turns them off.
                Logger.SetLogFile(logPath.Replace(".log", ".s370.log", StringComparison.Ordinal));
                Logger.SetLogLevel(Logger.LogLevel.Information);
                Logger.SetDestination(Logger.LogDestination.File);
                S370Log.Set(S370LogCategory.Machine | S370LogCategory.Cpu | S370LogCategory.Dasd | S370LogCategory.Console, true);
            }

            System370Machine m = new System370Machine();
            _machine = m;
            m.ConfigureFromArgs(args.ToArray());
            for (int i = 0; i < m.InstalledDevices.Count; i++)
            {
                Log("device " + m.InstalledDevices[i].Entry.AddressText + " " + m.InstalledDevices[i].Entry.TypeName + " " + m.InstalledDevices[i].Device.GetType().Name);
            }

            if (reply != null)
            {
                // The same path a user takes (console.auto-reply add 3215-009 "IEA101A" ""):
                // what the desktop host does first, the consoles become the machine's character devices.
                m.InitializeActivity();
                IMachineConsole? cons = m.CharacterDevices.FindDevice("3215-009");
                if (cons == null) Assert.Fail("no console 3215-009 in the machine's character devices");
                m.AutoReplies.Add(cons!, "IEA101A", reply, always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
                m.AutoReplies.Add(cons!, "IEA305A", reply, always: false, 0, ConsoleAutoReplyLineEnd.CarriageReturn);
                Log("auto-reply rules on 3215-009: IEA101A and IEA305A -> \"" + reply + "\" + Enter");
            }

            // Every I/O instruction and interruption goes through this wrapper on its way to the channels.
            m.S370.Channels = new LoggingChannels(this, m.Channels);

            m.PressLoadKey();
            long slots = 0;
            while (m.LoadIndicator && m.LoadFailure == null && slots < 10_000_000)
            {
                m.Run(1);
                slots++;
            }

            Log("IPL I/O ended after " + slots + " slots; load indicator " + m.LoadIndicator + "; PSW " + m.S370.Registers.Psw.ToString("X16") + (m.LoadFailure ?? string.Empty));
            if (m.LoadIndicator) Assert.Fail("IPL did not complete: " + m.LoadFailure);

            uint[] ringAddress = new uint[RingSize];
            ulong[] ringPsw = new ulong[RingSize];
            ulong[] ringBytes = new ulong[RingSize];
            uint[,] ringRegs = new uint[RingSize, 16];
            long[] ringStep = new long[RingSize];
            int ringPos = 0;

            // Old PSW slots: external 24, SVC 32, program 40, machine check 48, I/O 56.
            ulong[] oldPsw = new ulong[5];
            string[] oldName = { "external", "SVC", "program", "machine-check", "I/O" };
            for (int k = 0; k < 5; k++) oldPsw[k] = Read64(m, Absolute(m, (uint)(24 + (k * 8))));

            Dictionary<uint, long> hits = new Dictionary<uint, long>();
            long svcCount = 0;
            bool lastWait = false;
            ulong lastSamplePsw = 0;
            int samePsw = 0;
            string stopReason = "step limit";

            for (_step = 0; _step < limit; _step++)
            {
                S370Registers r = m.S370.Registers;
                uint ia = r.State.InstructionAddress & 0x00FFFFFFu;
                bool wait = r.WaitState;
                if (wait != lastWait)
                {
                    Log("wait state " + (wait ? "entered" : "left") + ", PSW " + r.Psw.ToString("X16"));
                    lastWait = wait;
                }

                uint real = ia;
                bool translated = m.S370.TranslationActive;
                bool fetchOk = true;
                if (translated && m.S370.Walk(ia, out real, out _) != S370ProgramInterruption.None) fetchOk = false;
                ulong bytes = 0;
                if (fetchOk && !wait)
                {
                    uint abs = Absolute(m, real);
                    if (abs + 6 <= (uint)m.MainStorage.Length)
                    {
                        for (int b = 0; b < 6; b++) bytes = (bytes << 8) | m.MainStorage[abs + b];
                    }
                }

                ringAddress[ringPos] = ia;
                ringPsw[ringPos] = r.Psw;
                ringBytes[ringPos] = bytes;
                ringStep[ringPos] = _step;
                for (int g = 0; g < 16; g++) ringRegs[ringPos, g] = r.GetGeneral(g);
                ringPos = (ringPos + 1) % RingSize;

                if (!wait)
                {
                    hits.TryGetValue(ia, out long h);
                    hits[ia] = h + 1;
                }

                if (!wait && fetchOk && (bytes >> 40) == 0x0A)
                {
                    svcCount++;
                    Log("SVC " + ((bytes >> 32) & 0xFF) + " at " + ia.ToString("X6") + " R0=" + r.GetGeneral(0).ToString("X8") + " R1=" + r.GetGeneral(1).ToString("X8") + " R15=" + r.GetGeneral(15).ToString("X8"));
                }

                // Both hosts type due console input (auto-replies included) at the top of each run
                // slice; this run steps one instruction at a time, so it drains every 10,000 steps,
                // the slice the hosts' tests use (S370ConsoleAutoReplyTests).
                if ((_step % 10_000) == 0)
                {
                    int typed = m.DrainConsoleInput();
                    if (typed > 0) Log("auto-reply typed " + typed + " line(s) at 009");
                }

                m.Run(1);

                for (int k = 0; k < 5; k++)
                {
                    ulong now = Read64(m, Absolute(m, (uint)(24 + (k * 8))));
                    if (now != oldPsw[k])
                    {
                        oldPsw[k] = now;
                        string extra = string.Empty;
                        if (k == 2)
                        {
                            // The instruction before the old PSW address (ILC halfwords back). GA22-7000:
                            // in BC mode the ILC is PSW bits 32-33; in EC mode (PSW bit 12) the PSW has
                            // no ILC and it is stored at real location 141 bits 5-6. The old PSW address
                            // is virtual when its DAT bit (bit 5) is on, so it is translated through the
                            // segment and page tables before storage is read (an address that does not
                            // translate is shown as such).
                            uint after = (uint)(now & 0x00FFFFFFu);
                            bool ec = ((now >> 51) & 1) != 0;
                            uint ilc = ec ? (uint)((m.MainStorage[Absolute(m, 141)] >> 1) & 3) : (uint)((now >> 30) & 3);
                            uint at = after - (ilc * 2);
                            bool dat = ec && ((now >> 58) & 1) != 0;
                            StringBuilder ib = new StringBuilder();
                            uint realAt = at;
                            if (dat && m.S370.Walk(at, out realAt, out _) != S370ProgramInterruption.None)
                            {
                                ib.Append("(not translatable)");
                            }
                            else
                            {
                                for (uint b = 0; b < 6 && Absolute(m, realAt + b) < (uint)m.MainStorage.Length; b++) ib.Append(m.MainStorage[Absolute(m, realAt + b)].ToString("X2"));
                            }

                            extra = " code " + Read16(m, Absolute(m, 142)).ToString("X4") + " ILC " + ilc + " TEA " + Read32(m, Absolute(m, 144)).ToString("X8")
                                + " bytes at " + at.ToString("X6") + (dat ? " (virtual, real " + realAt.ToString("X6") + ")" : string.Empty) + " " + ib;
                        }
                        Log(oldName[k] + " interruption: old PSW " + now.ToString("X16") + extra + ", new PSW " + m.S370.Registers.Psw.ToString("X16"));
                    }
                }

                if (m.S370.StopMode != RetroCore.CPU.Base.StopMode.NONE)
                {
                    stopReason = "CPU stopped: " + m.S370.StopMode + ", PSW " + m.S370.Registers.Psw.ToString("X16");
                    break;
                }

                if ((_step % 1_000_000) == 999_999)
                {
                    ulong psw = m.S370.Registers.Psw;
                    Log("SLICE " + (_step + 1) + ": PSW " + psw.ToString("X16") + " CR0 " + m.S370.Registers.CR0.ToString("X8") + " SVCs " + svcCount + " TOD " + (m.TodClock == null ? "-" : m.TodClock.GetType().Name));
                    LogTopAddresses(hits, 12);
                    hits.Clear();
                    if (psw == lastSamplePsw) samePsw++;
                    else samePsw = 0;
                    lastSamplePsw = psw;
                }
            }

            // The tail is always written, whatever was dropped before it.
            int dropped = Math.Max(0, _logLines - MaxLogLines);
            _logLines = 0;
            Log("STOP after " + _step + " steps: " + stopReason);
            Log("Registers: PSW " + m.S370.Registers.Psw.ToString("X16") + " CR0 " + m.S370.Registers.CR0.ToString("X8") + " CR1 " + m.S370.Registers.CR1.ToString("X8") + " prefix " + m.S370.Prefix.ToString("X8"));
            Log("Ring of the last " + RingSize + " instructions:");
            for (int n = 0; n < RingSize; n++)
            {
                int p = (ringPos + n) % RingSize;
                StringBuilder sb = new StringBuilder();
                sb.Append(ringStep[p]).Append(' ').Append(ringPsw[p].ToString("X16")).Append(' ').Append(ringBytes[p].ToString("X12"));
                sb.Append(' ').Append(m.S370.Disassembler.Format(ringBytes[p])).Append(" |");
                for (int g = 0; g < 16; g++) sb.Append(' ').Append(ringRegs[p, g].ToString("X8"));
                Log(sb.ToString());
            }

            Log("Console output:");
            _lastLine = string.Empty;
            Log(_console.ToString());
            Log("Log lines dropped: " + dropped);
            TestContext.Out.WriteLine("Steps " + _step + ", console:" + Environment.NewLine + _console);
            TestContext.Out.WriteLine(stopReason + "; SVCs " + svcCount + "; same PSW samples " + samePsw);
        }

        /// <summary>Copy a volume into the test folder.</summary>
        private string CopyVolume(string dasd, string name)
        {
            string copy = Path.Combine(_folder, name);
            File.Copy(Path.Combine(dasd, name), copy);
            return copy;
        }

        /// <summary>Write the most-run addresses of the slice.</summary>
        private void LogTopAddresses(Dictionary<uint, long> hits, int count)
        {
            uint[] keys = new uint[hits.Count];
            long[] values = new long[hits.Count];
            hits.Keys.CopyTo(keys, 0);
            hits.Values.CopyTo(values, 0);
            Array.Sort(values, keys);
            StringBuilder sb = new StringBuilder("  top:");
            for (int i = keys.Length - 1; i >= 0 && i >= keys.Length - count; i--) sb.Append(' ').Append(keys[i].ToString("X6")).Append('x').Append(values[i]);
            sb.Append("  distinct ").Append(keys.Length);
            Log(sb.ToString());
        }

        /// <summary>A real address made absolute with the prefix (GA22-7000-4 page 32).</summary>
        private static uint Absolute(System370Machine m, uint real)
        {
            uint prefix = m.S370.Prefix;
            if (real < 4096) return real + prefix;
            if (real >= prefix && real < prefix + 4096) return real - prefix;
            return real;
        }

        private static ulong Read64(System370Machine m, uint a) => ((ulong)Read32(m, a) << 32) | Read32(m, a + 4);

        private static uint Read32(System370Machine m, uint a) => ((uint)Read16(m, a) << 16) | Read16(m, a + 2);

        private static ushort Read16(System370Machine m, uint a) => (ushort)((m.MainStorage[a] << 8) | m.MainStorage[a + 1]);

        /// <summary>One line in the log, with the step count.</summary>
        private void Log(string text)
        {
            // The same line again (a TIO poll loop, for example) is counted, not written.
            if (text == _lastLine)
            {
                _repeats++;
                return;
            }

            if (_repeats > 0) Write("  (last line repeated " + _repeats.ToString(CultureInfo.InvariantCulture) + " more times)");
            _repeats = 0;
            _lastLine = text;
            Write(text);
        }

        private void Write(string text)
        {
            _logLines++;
            if (_logLines <= MaxLogLines) _log!.WriteLine("[" + _step.ToString(CultureInfo.InvariantCulture) + "] " + text);
        }

        /// <summary>The last line given to Log.</summary>
        private string _lastLine = string.Empty;

        /// <summary>How often it came again.</summary>
        private long _repeats;

        /// <summary>Decode the CCW chain the CAW names, and the console text.</summary>
        private string DecodeChain(ushort address)
        {
            System370Machine m = _machine!;
            uint caw = Read32(m, Absolute(m, 72));
            StringBuilder sb = new StringBuilder();
            sb.Append("CAW ").Append(caw.ToString("X8"));
            uint at = caw & 0x00FFFFF8u;
            for (int n = 0; n < MaxChainCcws; n++)
            {
                if (at + 8 > (uint)m.MainStorage.Length) break;
                byte cmd = m.MainStorage[at];
                uint data = Read32(m, at) & 0x00FFFFFFu;
                byte flags = m.MainStorage[at + 4];
                ushort count = Read16(m, at + 6);
                sb.Append("\n      CCW@").Append(at.ToString("X6")).Append(' ').Append(cmd.ToString("X2")).Append(' ').Append(data.ToString("X6")).Append(" fl ").Append(flags.ToString("X2")).Append(" n ").Append(count);
                if (cmd == 0x08)
                {
                    // A TIC back (a search loop) is not followed; the chain goes on after it.
                    if (data > at) at = data;
                    else at += 8;
                    continue;
                }

                if ((flags & 0x80) == 0 && count <= 16 && data + count <= (uint)m.MainStorage.Length)
                {
                    sb.Append(" data ");
                    for (int b = 0; b < count; b++) sb.Append(m.MainStorage[data + b].ToString("X2"));
                }
                else if (count > 0 && data + Math.Min(count, (ushort)16) <= (uint)m.MainStorage.Length)
                {
                    sb.Append(" first ");
                    for (int b = 0; b < Math.Min(count, (ushort)16); b++) sb.Append(m.MainStorage[data + b].ToString("X2"));
                }

                // A write to the 3215 at 009: its text.
                if (address == 0x009 && (cmd & 3) == 1 && cmd != 0x03 && data + count <= (uint)m.MainStorage.Length)
                {
                    StringBuilder text = new StringBuilder();
                    for (int b = 0; b < count; b++) text.Append(S370Ebcdic037.ToUnicode(m.MainStorage[data + b]));
                    sb.Append(" TEXT \"").Append(text).Append('"');
                    _console.Append(text).Append('\n');
                }

                if ((flags & 0xC0) == 0) break;
                at += 8;
            }

            return sb.ToString();
        }

        /// <summary>Keep a device's last chain, and where a Sense in it stores its bytes.</summary>
        private void RememberChain(ushort ioAddress, string chain)
        {
            System370Machine m = _machine!;
            _lastChain[ioAddress] = chain;
            uint at = Read32(m, Absolute(m, 72)) & 0x00FFFFF8u;
            if (m.MainStorage[at] == 0x04)
            {
                _senseAt[ioAddress] = Read32(m, at) & 0x00FFFFFFu;
                _senseCount[ioAddress] = Read16(m, at + 6);
            }
            else
            {
                _senseAt.Remove(ioAddress);
            }
        }

        /// <summary>
        /// At a device's interruption: the sense bytes a Sense chain stored (read at its channel
        /// end, which this interruption is), and on unit check the failing chain again in full.
        /// </summary>
        private void AfterInterruption(ushort ioAddress, ulong csw)
        {
            System370Machine m = _machine!;
            byte unitStatus = (byte)(csw >> 24);
            if (_senseAt.TryGetValue(ioAddress, out uint data))
            {
                int count = _senseCount[ioAddress];
                ushort residual = (ushort)csw;
                StringBuilder sb = new StringBuilder("SENSE " + ioAddress.ToString("X3") + " (" + (count - residual) + " bytes at " + data.ToString("X6") + "):");
                for (int b = 0; b < count - residual && data + b < (uint)m.MainStorage.Length; b++)
                {
                    if ((b & 3) == 0) sb.Append(' ');
                    sb.Append(m.MainStorage[data + (uint)b].ToString("X2"));
                }

                _senseAt.Remove(ioAddress);
                Log(sb.ToString());
            }

            if ((unitStatus & 0x02) != 0)
            {
                _unitChecks++;
                if (_unitChecks <= MaxUnitChecksLogged && _lastChain.TryGetValue(ioAddress, out string? chain))
                {
                    Log("UNIT CHECK #" + _unitChecks + " on " + ioAddress.ToString("X3") + ", its chain: " + chain);
                }
            }
        }

        /// <summary>Passes every channel call on, and logs it.</summary>
        private sealed class LoggingChannels : IS370Channels, IS370ChannelPrefixing
        {
            private readonly S370Tk5BootDiagnosticTests _owner;
            private readonly RetroCore.Buses.S370Channel.S370ChannelSubsystem _inner;

            public LoggingChannels(S370Tk5BootDiagnosticTests owner, RetroCore.Buses.S370Channel.S370ChannelSubsystem inner)
            {
                _owner = owner;
                _inner = inner;
            }

            public void PrefixChanged(uint prefix) => _inner.PrefixChanged(prefix);

            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                bool taken = _inner.TryTakeInterruption(enabledChannels, out ioAddress, out csw);
                if (taken)
                {
                    _owner.Log("I/O INT " + ioAddress.ToString("X3") + " CSW " + csw.ToString("X16"));
                    _owner.AfterInterruption(ioAddress, csw);
                }

                return taken;
            }

            public int StartIo(ushort ioAddress, bool fastRelease)
            {
                string chain = _owner.DecodeChain(ioAddress);
                _owner.RememberChain(ioAddress, chain);
                int cc = _inner.StartIo(ioAddress, fastRelease);
                _owner.Log((fastRelease ? "SIOF " : "SIO ") + ioAddress.ToString("X3") + " cc" + cc + " at " + (_owner._machine!.S370.Registers.State.CurrentInstructionAddress & 0xFFFFFF).ToString("X6") + " " + chain
                    + (cc == 1 ? " CSW " + Read64(_owner._machine!, Absolute(_owner._machine!, 64)).ToString("X16") : string.Empty));
                return cc;
            }

            public int TestIo(ushort ioAddress, bool clear)
            {
                int cc = _inner.TestIo(ioAddress, clear);
                _owner.Log((clear ? "CLRIO " : "TIO ") + ioAddress.ToString("X3") + " cc" + cc + (cc == 1 ? " CSW " + Read64(_owner._machine!, Absolute(_owner._machine!, 64)).ToString("X16") : string.Empty));
                return cc;
            }

            public int HaltIo(ushort ioAddress, bool deviceOnly)
            {
                int cc = _inner.HaltIo(ioAddress, deviceOnly);
                _owner.Log((deviceOnly ? "HDV " : "HIO ") + ioAddress.ToString("X3") + " cc" + cc);
                return cc;
            }

            public int TestChannel(int channel)
            {
                int cc = _inner.TestChannel(channel);
                _owner.Log("TCH " + channel + " cc" + cc);
                return cc;
            }

            public int StoreChannelId(int channel)
            {
                int cc = _inner.StoreChannelId(channel);
                _owner.Log("STIDC " + channel + " cc" + cc);
                return cc;
            }
        }
    }
}
