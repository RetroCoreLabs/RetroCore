//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Common;
using NUnit.Framework;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.Dasd;
using RetroIO.Storage.Ckd;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The S/370 log parts (<see cref="S370Log"/>, command <c>s370.log</c>): with them on, an IPL
    /// from a small test disk writes the expected machine, channel, disk and CPU lines in order
    /// through the shared <see cref="Logger"/>; with them off it writes nothing.
    /// </summary>
    /// <remarks>
    /// The logger and the switches are process-wide, so the fixture is not run in parallel with
    /// others, and it puts back the logger's destinations and level after each test.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class S370LoggingTests
    {
        /// <summary>The lines the logger gave the event destination during the test.</summary>
        private readonly List<string> _lines = new List<string>();

        /// <summary>The machines a test made; disposed in TearDown so their image files close.</summary>
        private readonly List<System370Machine> _machines = new List<System370Machine>();

        /// <summary>A folder in %TEMP% for this test's image, deleted after it.</summary>
        private string _folder = string.Empty;

        /// <summary>The logger destinations before the test.</summary>
        private Logger.LogDestination _destinationBefore;

        /// <summary>The logger level before the test.</summary>
        private Logger.LogLevel _levelBefore;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-logging-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _destinationBefore = Logger.GetDestination();
            _levelBefore = Logger.GetLogLevel();
            S370Log.Set(S370LogCategory.All, false);
            Logger.SetDestination(Logger.LogDestination.Event);
            Logger.SetLogLevel(Logger.LogLevel.Debug);
            Logger.OnLogDebugMessage += Collect;
        }

        [TearDown]
        public void TearDown()
        {
            Logger.OnLogDebugMessage -= Collect;
            S370Log.Set(S370LogCategory.All, false);
            Logger.SetDestination(_destinationBefore);
            Logger.SetLogLevel(_levelBefore);
            for (int i = 0; i < _machines.Count; i++) _machines[i].Dispose();
            _machines.Clear();
            _lines.Clear();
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
        public void The_disk_speed_setting_reaches_the_drives_instant_by_default()
        {
            // Ronny 2026-12-05: instant is the default, real the drives' own times.
            string path = IplImage();
            string second = Path.Combine(_folder, "second.350");
            File.Copy(path, second);
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path });
            S370Dasd disk = (S370Dasd)m.InstalledDevices[1].Device;
            Assert.That(disk.InstantTiming, Is.True, "instant is the default");

            m.ConfigureFromArgs(new[] { "--disk-speed=real" });
            Assert.That(disk.InstantTiming, Is.False, "real reaches the installed drive");

            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + second });
            Assert.That(m.InstalledDevices[1].Device, Is.Not.SameAs(disk), "a new drive");
            Assert.That(((S370Dasd)m.InstalledDevices[1].Device).InstantTiming, Is.False, "a drive the device list makes again gets the setting too");

            m.ConfigureFromArgs(new[] { "--disk-speed=INSTANT" });
            Assert.That(((S370Dasd)m.InstalledDevices[1].Device).InstantTiming, Is.True);
            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--disk-speed=fast" }));
        }

        [Test]
        public void With_every_part_on_an_IPL_writes_the_expected_lines_in_order()
        {
            string path = IplImage();
            S370Log.Set(S370LogCategory.All, true);
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });

            m.PressLoadKey();
            m.Run(100_000);

            Assert.That(m.LoadIndicator, Is.False, m.LoadFailure);
            Assert.That(m.S370.Registers.WaitState, Is.True, "the program ran its SVC into the wait PSW");
            WriteLines();

            // The lines a reader follows the IPL by, in the order they must come.
            string[] expected =
            {
                "[S370 Channel] device type 3215 attached at 009",
                "[S370 Machine] power on: System370, storage 16384 KB, 1 device(s) on the device list",
                "[S370 Machine] reset: CPU reset, I/O system reset, machine time from zero",
                "[S370 Channel] device type 3350 attached at 190",
                "[S370 Machine] load key: initial program reset, then IPL from 190",
                // No "CPU NONE -> STOP: CPU reset" line here: power-on already left the CPU in the
                // stopped state (GA22-7000-4 page 52, "CPU Power-On Reset": initial CPU reset;
                // page 31: the stopped state follows a CPU reset), so the load key's CPU reset
                // changes no state and logs no change. The test used to expect a CPU running
                // from power-on.
                "[S370 Channel] I/O system reset: every subchannel available, system reset to every device",
                "[S370 Channel] IPL from 190: implied read CCW goes to the device in 1 ms",
                "[S370 Machine] IPL I/O operation started on 190",
                "[S370 Channel] dev 190 CCW at 000000 (IPL implied): cmd 02 data 000000 flags 60 CC+SLI count 0018 key 0",
                "[S370 DASD] 3350 on 3880 190 cmd 02 ReadIpl received, initial status 0",
                "[S370 DASD] 3350 on 3880 190 cmd 02 ReadIpl at CCHH 00000000 record CCHHR 0000000001: status CE+DE",
                "[S370 Channel] dev 190 ending status unit CE+DE, ch 0, residual count 0000",
                "[S370 Channel] dev 190 CCW at 000008 (command chain): cmd 06 data 000200 flags 60 CC+SLI count 0018 key 0",
                "[S370 DASD] 3350 on 3880 190 cmd 06 ReadData received, initial status 0",
                "[S370 DASD] 3350 on 3880 190 cmd 06 ReadData at CCHH 00000000 record CCHHR 0000000002: status CE+DE",
                "[S370 Channel] dev 190 ending status unit CE+DE, ch 0, residual count 0000",
                "[S370 Channel] dev 190 CCW at 000010 (command chain): cmd 06 data 000060 flags 20 SLI count 0008 key 0",
                "[S370 DASD] 3350 on 3880 190 cmd 06 ReadData at CCHH 00000000 record CCHHR 0000000003: status CE+DE",
                "[S370 Channel] dev 190 ending status unit CE+DE, ch 0, residual count 0000",
                "[S370 Channel] IPL from 190 ended complete: unit CE+DE, ch 0",
                "[S370 CPU] CPU STOP -> running (PSW 0000000000000200)",
                "[S370 Machine] IPL from 190 complete: PSW 0000000000000200 (BC mode, address stored at 2), load indicator off",
                "[S370 CPU] supervisor-call interruption code 0005 ILC 1: old PSW 0000000540000202 stored at 020, new PSW 0002000000000ABC",
                "[S370 CPU] wait state entered: PSW 0002000000000ABC introduced by supervisor-call interruption",
                "[S370 CPU] CPU NONE -> WAIT: Wait state: PSW 0002000000000ABC",
                "[S370 Machine] machine stops: CPU WAIT - Wait state: PSW 0002000000000ABC",
            };

            int at = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                int found = IndexFrom(expected[i], at);
                Assert.That(found, Is.GreaterThanOrEqualTo(0), "line " + i + " '" + expected[i] + "' not found after line " + at + " of the log");
                at = found + 1;
            }
        }

        /// <summary>
        /// A posted problem and a load that did not complete are in the log with every part off.
        /// </summary>
        [Test]
        public void Problems_reach_the_log_with_every_part_off()
        {
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--ipl-device=190" });
            m.PostProblem("the test problem");
            m.PressLoadKey();
            m.Run(10_000);
            WriteLines();

            Assert.That(m.LoadFailure, Is.Not.Null, "precondition: nothing is at 190");
            Assert.That(IndexFrom("[S370 Machine] the test problem", 0), Is.GreaterThanOrEqualTo(0));
            Assert.That(IndexFrom("[S370 Machine] load did not complete: " + m.LoadFailure, 0), Is.GreaterThanOrEqualTo(0));
        }

        /// <summary>
        /// The CPU run on zeroed storage takes the same program interruption for ever (operation
        /// exception at 0, zero new PSW): one line and counts at 10, 100, ... repeats, the total
        /// when the run ends. One line each filled an 18 GB log queue (2026-12-02).
        /// </summary>
        [Test]
        public void A_program_interruption_that_repeats_is_counted_not_repeated()
        {
            S370Log.Set(S370LogCategory.Cpu, true);
            System370Machine m = NewMachine();
            m.PressStartKey();
            m.Run(5_000);
            m.PressStopKey();
            m.Run(100);
            WriteLines();

            int first = IndexFrom("[S370 CPU] program interruption code 0001 Operation", 0);
            Assert.That(first, Is.GreaterThanOrEqualTo(0), "the interruption itself is a line");
            int at = IndexFrom("[S370 CPU] the same program interruption (code 0001, old PSW 0000000140000002) repeated 10 times so far", first);
            at = IndexFrom("[S370 CPU] the same program interruption (code 0001, old PSW 0000000140000002) repeated 100 times so far", at);
            at = IndexFrom("[S370 CPU] the same program interruption (code 0001, old PSW 0000000140000002) repeated 1000 times so far", at);
            Assert.That(at, Is.GreaterThan(first), "counts at 10, 100, 1000");
            Assert.That(IndexFrom("[S370 CPU] the same program interruption (code 0001, old PSW 0000000140000002) repeated 4999 times in all", at), Is.GreaterThan(at), "the total when STOP ended the run");
            int lines = 0;
            for (int i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].StartsWith("[S370 CPU] program interruption", StringComparison.Ordinal)) lines++;
            }

            Assert.That(lines, Is.LessThanOrEqualTo(3), "program interruption lines");
        }

        [Test]
        public void With_every_part_off_an_IPL_writes_no_S370_line()
        {
            string path = IplImage();
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });

            m.PressLoadKey();
            m.Run(100_000);

            Assert.That(m.LoadIndicator, Is.False, m.LoadFailure);
            Assert.That(m.S370.Registers.WaitState, Is.True, "the same IPL ran");
            Assert.That(CountS370Lines(), Is.EqualTo(0), "no part is on");
        }

        [Test]
        public void A_part_on_writes_nothing_while_the_log_goes_nowhere()
        {
            string path = IplImage();
            S370Log.Set(S370LogCategory.All, true);
            Logger.SetDestination(Logger.LogDestination.Disabled);
            Assert.That(S370Log.IsOn(S370LogCategory.Channel), Is.False, "no destination: IsOn says no, so no text is built");
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });

            m.PressLoadKey();
            m.Run(100_000);

            Assert.That(m.LoadIndicator, Is.False, m.LoadFailure);
            Assert.That(CountS370Lines(), Is.EqualTo(0));
        }

        [Test]
        public void Only_the_parts_switched_on_write_lines()
        {
            string path = IplImage();
            S370Log.Set(S370LogCategory.Dasd, true);
            System370Machine m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + path, "--ipl-device=190" });

            m.PressLoadKey();
            m.Run(100_000);

            int dasd = 0;
            for (int i = 0; i < _lines.Count; i++)
            {
                if (!_lines[i].StartsWith("[S370", StringComparison.Ordinal)) continue;
                Assert.That(_lines[i], Does.StartWith("[S370 DASD] "), "only the disk part is on");
                dasd++;
            }

            Assert.That(dasd, Is.EqualTo(6), "three commands, each at selection and at its end");
        }

        [Test]
        public void The_s370_log_command_switches_parts_and_refuses_an_unknown_name()
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new S370LogCommandModule());
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);

            Assert.That(dispatcher.InvokeText("s370.log channel,dasd on", ctx).Success, Is.True);
            Assert.That(S370Log.Enabled, Is.EqualTo(S370LogCategory.Channel | S370LogCategory.Dasd));
            Assert.That(ctx.Sink.Lines[ctx.Sink.Lines.Count - 1], Is.EqualTo("S/370 log parts on: channel,dasd"));

            Assert.That(dispatcher.InvokeText("s370.log dasd off", ctx).Success, Is.True);
            Assert.That(S370Log.Enabled, Is.EqualTo(S370LogCategory.Channel));

            Assert.That(dispatcher.InvokeText("s370.log all", ctx).Success, Is.True);
            Assert.That(S370Log.Enabled, Is.EqualTo(S370LogCategory.All), "no state means on");

            int errors = ctx.Sink.Errors.Count;
            dispatcher.InvokeText("s370.log disks on", ctx);
            Assert.That(ctx.Sink.Errors.Count, Is.EqualTo(errors + 1));
            Assert.That(ctx.Sink.Errors[errors], Does.Contain("Unknown S/370 log part"));
            Assert.That(S370Log.Enabled, Is.EqualTo(S370LogCategory.All), "nothing changed");

            Assert.That(dispatcher.InvokeText("s370.log all off", ctx).Success, Is.True);
            Assert.That(S370Log.Enabled, Is.EqualTo(S370LogCategory.None));
            Assert.That(ctx.Sink.Lines[ctx.Sink.Lines.Count - 1], Is.EqualTo("S/370 log parts on: none"));
        }

        /// <summary>
        /// The TK5 IPL (as <see cref="S370Tk5IplTests"/>) with every log part on and the log going
        /// to a file, so a boot can be read from it. Copies of the four volumes TK5 needs go to a
        /// folder under the <c>s370-work</c> run parameter (default %TEMP%); the volume copies are
        /// deleted afterwards and the log file is kept, its path printed.
        /// </summary>
        [Test]
        [Explicit("Copies about 70 MB of TK5 volumes and IPLs them with every log part on; needs the TK5 download.")]
        public void TK5_IPL_with_every_part_logged_to_a_file()
        {
            string dasd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd");
            Assert.That(Directory.Exists(dasd), Is.True, "the TK5 volumes are not at " + dasd);
            string root = TestContext.Parameters.Get("s370-work", Path.GetTempPath());
            string work = Path.Combine(root, "s370-tk5-log-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            string log = Path.Combine(work, "tk5-ipl.log");
            string[] names = { "tk5res.390", "tk5cat.391", "page00.248", "spool0.249" };
            Logger.OnLogDebugMessage -= Collect;
            Assert.That(Logger.TrySetLogFile(log, out string? error), Is.True, error);
            Logger.SetDestination(Logger.LogDestination.File);
            try
            {
                for (int i = 0; i < names.Length; i++) File.Copy(Path.Combine(dasd, names[i]), Path.Combine(work, names[i]));
                S370Log.Set(S370LogCategory.All, true);
                StringBuilder seen = new StringBuilder();
                long total = 0;
                using (System370Machine m = new System370Machine())
                {
                    m.ConfigureFromArgs(new[]
                    {
                        "--ipl-device=390",
                        "--device1=3390:390:" + Path.Combine(work, "tk5res.390"),
                        "--device2=3390:391:" + Path.Combine(work, "tk5cat.391"),
                        "--device3=3350:248:" + Path.Combine(work, "page00.248"),
                        "--device4=3350:249:" + Path.Combine(work, "spool0.249"),
                    });
                    m.PrimaryConsole.OnByteOutput += b => seen.Append((char)b);
                    m.PrimaryConsole.OnBytesOutput += d => { for (int k = 0; k < d.Length; k++) seen.Append((char)d[k]); };
                    m.Run(1000);
                    m.PressLoadKey();
                    for (int i = 0; i < 20000 && seen.ToString().IndexOf("IEA", StringComparison.Ordinal) < 0; i++) total += m.Run(100000);
                    TestContext.Out.WriteLine("run state " + m.RunState + ", PSW " + m.S370.Registers.Psw.ToString("X16") + ", load lamp " + m.LoadIndicator
                        + ", failure " + (m.LoadFailure ?? "none") + ", instructions " + total);
                }

                TestContext.Out.WriteLine("console: " + seen);
                TestContext.Out.WriteLine("log file: " + log);
            }
            finally
            {
                S370Log.Set(S370LogCategory.All, false);
                Logger.SetDestination(_destinationBefore);
                Logger.SetLogFile(null);
                for (int i = 0; i < names.Length; i++)
                {
                    try { File.Delete(Path.Combine(work, names[i])); } catch (IOException) { }
                }
            }

            Assert.That(new FileInfo(log).Length, Is.GreaterThan(0), "the IPL wrote lines");
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>The logger's event destination: keep the line.</summary>
        /// <param name="message">The log message.</param>
        private void Collect(Logger.CoreLogMessage message) => _lines.Add(message.LogMessage);

        /// <summary>Print the collected lines, so a failing run shows what was logged.</summary>
        private void WriteLines()
        {
            for (int i = 0; i < _lines.Count; i++) TestContext.Out.WriteLine(i.ToString("D3") + " " + _lines[i]);
        }

        /// <summary>The first collected line at or after <paramref name="from"/> that starts with <paramref name="start"/>.</summary>
        /// <param name="start">The start of the line.</param>
        /// <param name="from">The first index to look at.</param>
        /// <returns>The index, or -1.</returns>
        private int IndexFrom(string start, int from)
        {
            for (int i = from; i < _lines.Count; i++)
            {
                if (_lines[i].StartsWith(start, StringComparison.Ordinal)) return i;
            }

            return -1;
        }

        /// <summary>How many collected lines are S/370 lines.</summary>
        /// <returns>The count.</returns>
        private int CountS370Lines()
        {
            int n = 0;
            for (int i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].StartsWith("[S370", StringComparison.Ordinal)) n++;
            }

            return n;
        }

        /// <summary>A machine disposed after the test.</summary>
        /// <returns>The machine.</returns>
        private System370Machine NewMachine()
        {
            System370Machine m = new System370Machine();
            _machines.Add(m);
            return m;
        }

        /// <summary>
        /// A one-cylinder 3350 image whose track 0 holds: R1 the IPL record (PSW BC mode at 0x200;
        /// CCW at 8 reads R2 into 0x200 and chains; CCW at 16 reads R3 into 0x60), R2 the program
        /// (SVC 5), R3 the SVC new PSW (a disabled wait at 0xABC).
        /// </summary>
        /// <returns>The full path.</returns>
        private string IplImage()
        {
            byte[] ipl =
            {
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00,
                S370DasdCommand.ReadData, 0x00, 0x02, 0x00, 0x60, 0x00, 0x00, 0x18,
                S370DasdCommand.ReadData, 0x00, 0x00, 0x60, 0x20, 0x00, 0x00, 0x08,
            };
            byte[] program =
            {
                0x0A, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            };
            byte[] svcNew = { 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x0A, 0xBC };

            string path = Path.Combine(_folder, "log.350");
            using CkdImage image = CkdImage.Create(path, CkdDeviceTable.FindByName("3350"), CkdImageFormat.Plain, 1, CkdCompression.None, "TEST");
            CkdTrackBuilder b = new CkdTrackBuilder(0, 0, image.TrackSize);
            b.AddRecord0();
            b.AddRecord(1, Array.Empty<byte>(), ipl);
            b.AddRecord(2, Array.Empty<byte>(), program);
            b.AddRecord(3, Array.Empty<byte>(), svcNew);
            image.WriteTrack(0, 0, b.Finish().Span);
            return path;
        }

        /// <summary>A command context with no host, running everything inline.</summary>
        private sealed class RecordingContext : ICommandContext
        {
            public event ContextChanged? HostChanged;

            public object? Host => null;

            public RecordingSink Sink { get; } = new RecordingSink();

            public ICommandOutputSink Output => Sink;

            public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

            public IServiceProvider Services { get; } = new NullServices();

            public bool IsOnMachineThread => true;

            public void InvokeOnMachineThread(MachineThreadAction action)
            {
                action();
                _ = HostChanged;
            }

            private sealed class NullServices : IServiceProvider
            {
                public object? GetService(Type serviceType) => null;
            }
        }

        /// <summary>Keeps what the commands write.</summary>
        private sealed class RecordingSink : ICommandOutputSink
        {
            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public void WriteText(string text) => Lines.Add(text);

            public void WriteLine(string line) => Lines.Add(line);

            public void WriteError(string message) => Errors.Add(message);

            public void WriteTable(ITableModel table)
            {
            }

            public void WriteTree(ITreeModel tree)
            {
            }

            public void WriteProgress(IProgressModel progress)
            {
            }
        }
    }
}
