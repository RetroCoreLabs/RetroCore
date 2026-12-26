//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Devices.S370.Ctc;
using RetroCore.Devices.S370.Dasd;
using RetroCore.Devices.S370.Tape;
using RetroCore.Devices.S370.UnitRecord;
using RetroIO.Storage.Ckd;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The operator's device commands while the machine runs (tape and disk mount and unmount, a
    /// deck into a reader, the end-of-file, start and stop keys), problems reported on host
    /// threads reaching the machine's problem list, and the CTC adapter on the scheduler.
    /// </summary>
    [TestFixture]
    public class S370MachineOperatorTests
    {
        /// <summary>How long a test waits for something another thread does.</summary>
        private const int WaitMilliseconds = 5000;

        /// <summary>A folder in %TEMP% for this test's files, deleted after it.</summary>
        private string _folder = string.Empty;

        /// <summary>The machines a test made; disposed in TearDown so their files and ports close.</summary>
        private readonly List<S370MachineBase> _machines = new List<S370MachineBase>();

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-s370-operator-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _machines.Count; i++) _machines[i].Dispose();
            _machines.Clear();
            try
            {
                Directory.Delete(_folder, true);
            }
            catch (IOException)
            {
                // A file still open after a failed test; NUnit reports the failure itself.
            }
        }

        // ------------------------------------------------------------------ problems from other threads

        [Test]
        public void A_deck_the_card_reader_port_refuses_reaches_the_problem_list_on_the_machine_thread()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3505:00C:*:text:0" });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            m.Run(10);
            S370CardReaderPortService port = (S370CardReaderPortService)m.InstalledDevices[1].Service!;
            Assert.That(port.Socket.LocalPort, Is.GreaterThan(0), "the deck port is listening");

            // A connection that sends no cards: the port refuses it on its own thread.
            using (TcpClient client = new TcpClient("127.0.0.1", port.Socket.LocalPort))
            {
            }

            bool seen = SpinWait.SpinUntil(() =>
            {
                m.Run(10);
                return m.Problems.Count > 0;
            }, WaitMilliseconds);
            Assert.That(seen, Is.True, "the refused deck reached Problems");
            Assert.That(m.Problems[0], Does.Contain("00C").And.Contain("no cards"));
        }

        [Test]
        public void A_CTC_link_problem_reaches_the_problem_list_on_the_machine_thread()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3088:610:X:listen:127.0.0.1:0" });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            m.Run(10);
            S370CtcLinkService link = (S370CtcLinkService)m.InstalledDevices[1].Service!;

            // A frame that is not the hello of the other side: one byte, message type FF.
            using (TcpClient client = new TcpClient("127.0.0.1", link.Adapter.ListenPort))
            {
                client.GetStream().Write(new byte[] { 0x00, 0x01, 0xFF }, 0, 3);
                bool seen = SpinWait.SpinUntil(() =>
                {
                    m.Run(10);
                    return m.Problems.Count > 0;
                }, WaitMilliseconds);
                Assert.That(seen, Is.True, "the link problem reached Problems");
            }

            Assert.That(m.Problems[0], Does.Contain("610").And.Contain("not the other side"));
        }

        [Test]
        public void A_problem_posted_from_another_thread_waits_for_the_machine_thread()
        {
            S370MachineBase m = NewMachine();
            Thread t = new Thread(() => m.PostProblem("from another thread"));
            t.Start();
            t.Join();
            Assert.That(m.Problems.Count, Is.EqualTo(0), "not added on the posting thread");
            Assert.That(m.ApplyPostedProblems(), Is.EqualTo(1));
            Assert.That(m.Problems[0], Is.EqualTo("from another thread"));
        }

        // ------------------------------------------------------------------ the CTC on the scheduler

        [Test]
        public void The_CTC_adapter_is_ticked_by_the_scheduler()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3088:610:X:listen:127.0.0.1:0" });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            S370CtcAdapter adapter = (S370CtcAdapter)m.InstalledDevices[1].Device;

            // The I/O interface switch takes effect at the adapter's next tick (GA22-6983-0 page 11):
            // with no operation going on, the indicator lights at once.
            adapter.SetInterfaceSwitch(false);
            Assert.That(adapter.InterfaceDisabledIndicator, Is.False, "nothing happens before a tick");
            m.Run(10);
            Assert.That(adapter.InterfaceDisabledIndicator, Is.True, "the machine's run ticked the adapter");
        }

        // ------------------------------------------------------------------ tape

        [Test]
        public void Tape_mount_and_unmount_commands_load_and_remove_a_reel()
        {
            string tape = NewTape("t.aws");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3420:480" });
            S370TapeDrive drive = (S370TapeDrive)m.InstalledDevices[1].Device;
            Commands c = new Commands(m);

            Assert.That(drive.Ready, Is.False, "no reel");
            Assert.That(c.Run("s370.tape-mount 480 " + tape + " ro"), Is.True, c.LastError);
            Assert.That(drive.Ready, Is.True);
            Assert.That(drive.FileProtected, Is.True, "ro: no write enable ring");
            Assert.That(c.Run("s370.tape-mount 480 " + tape), Is.False);
            Assert.That(c.LastError, Does.Contain("already has a tape"));

            Assert.That(c.Run("s370.tape-unmount 480"), Is.True, c.LastError);
            Assert.That(drive.Ready, Is.False);
            Assert.That(drive.Image, Is.Null);
            Assert.That(m.InstalledDevices[1].Owned, Is.Null, "the image file was closed");
            Assert.That(c.Run("s370.tape-unmount 480"), Is.False);
            Assert.That(c.LastError, Does.Contain("no tape"));

            Assert.That(c.Run("s370.tape-mount 480 " + tape + " rw"), Is.True, c.LastError);
            Assert.That(drive.FileProtected, Is.False);
            Assert.That(c.Run("s370.tape-mount 009 " + tape), Is.False);
            Assert.That(c.LastError, Does.Contain("not a tape unit"));
            Assert.That(c.Run("s370.tape-mount 481 " + tape), Is.False);
            Assert.That(c.LastError, Does.Contain("No device"));
            Assert.That(c.Run("s370.tape-mount 480 " + tape + " wx"), Is.False);
            Assert.That(c.LastError, Does.Contain("rw or ro"));
        }

        // ------------------------------------------------------------------ disk

        [Test]
        public void Disk_unmount_and_mount_commands_change_the_volume()
        {
            string first = NewImage("3350", "a.3350");
            string second = NewImage("3350", "b.3350");
            string other = NewImage("3330", "c.3330");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3350:190:" + first });
            S370Dasd disk = (S370Dasd)m.InstalledDevices[1].Device;
            Commands c = new Commands(m);

            Assert.That(c.Run("s370.disk-mount 190 " + second), Is.False);
            Assert.That(c.LastError, Does.Contain("already has a volume"));
            Assert.That(c.Run("s370.disk-unmount 190"), Is.True, c.LastError);
            Assert.That(disk.Image, Is.Null);
            Assert.That(c.Run("s370.disk-mount 190 " + other), Is.False, "a 3330 volume on a 3350");
            Assert.That(disk.Image, Is.Null);
            Assert.That(c.Run("s370.disk-mount 190 " + Path.Combine(_folder, "none.3350")), Is.False);
            Assert.That(c.LastError, Does.Contain("does not exist"));
            Assert.That(c.Run("s370.disk-mount 190 " + second + " ro"), Is.True, c.LastError);
            Assert.That(disk.Image, Is.Not.Null);
            Assert.That(disk.Image!.IsWritable, Is.False);
        }

        // ------------------------------------------------------------------ unit record

        [Test]
        public void A_deck_command_and_the_reader_keys_make_the_reader_ready()
        {
            string deck = Path.Combine(_folder, "job.txt");
            File.WriteAllText(deck, "ABC\nDEF\nGHI\n");
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=2540R:00C" });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            S370CardReader2540 reader = (S370CardReader2540)m.InstalledDevices[1].Device;
            Commands c = new Commands(m);

            Assert.That(c.Run("s370.deck 00C " + deck), Is.True, c.LastError);
            Assert.That(reader.HopperCount, Is.EqualTo(3));
            Assert.That(reader.Ready, Is.False, "no key pressed yet");
            Assert.That(c.Run("s370.button 00C eof"), Is.True, c.LastError);
            Assert.That(reader.EndOfFile, Is.True);
            Assert.That(c.Run("s370.button 00C ready"), Is.True, c.LastError);
            for (int i = 0; i < 20 && !reader.Ready; i++) m.Run(100_000);
            Assert.That(reader.Ready, Is.True, "the run-in ended and the reader is ready");

            Assert.That(c.Run("s370.button 00C not-ready"), Is.True, c.LastError);
            Assert.That(reader.Ready, Is.False);
            Assert.That(reader.EndOfFile, Is.False, "the stop key resets end of file");
            Assert.That(c.Run("s370.deck 00C " + deck + " ebcdic"), Is.False);
            Assert.That(c.LastError, Does.Contain("text or binary"));
            Assert.That(c.Run("s370.button 009 eof"), Is.False);
            Assert.That(c.LastError, Does.Contain("has no key named 'eof'"), "the console at 009 has no end-of-file key");
        }

        [Test]
        public void The_ready_and_not_ready_commands_work_the_printer_keys()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=1403:00E:" + Path.Combine(_folder, "p.txt"), "--device2=3211:002:" + Path.Combine(_folder, "q.txt") });
            S370Printer1403 p1403 = (S370Printer1403)m.InstalledDevices[1].Device;
            S370Printer3211 p3211 = (S370Printer3211)m.InstalledDevices[2].Device;
            Commands c = new Commands(m);

            Assert.That(p1403.Ready, Is.True);
            Assert.That(c.Run("s370.button 00E not-ready"), Is.True, c.LastError);
            Assert.That(p1403.Ready, Is.False);
            Assert.That(c.Run("s370.button 00E ready"), Is.True, c.LastError);
            Assert.That(p1403.Ready, Is.True);
            Assert.That(c.Run("s370.button 002 not-ready"), Is.True, c.LastError);
            Assert.That(p3211.Ready, Is.False);
            Assert.That(c.Run("s370.button 009 ready"), Is.True, "the console has a READY key (GC38-0015-2)");

            // The same keys by console port, as the window app's key bar presses them.
            Assert.That(c.Run("console.key 3215-009 not-ready"), Is.True, c.LastError);
            Assert.That(((RetroCore.Devices.S370.Console.S370ConsolePrinterKeyboard)m.InstalledDevices[0].Device).Ready, Is.False);
            Assert.That(c.Run("console.key 3215-009 ready"), Is.True, c.LastError);
            Assert.That(c.Run("console.key 3215-009"), Is.True, c.LastError);
            Assert.That(c.Run("console.key 3215-009 eof"), Is.False);
            Assert.That(c.Run("console.key nosuch request"), Is.False);
            Assert.That(c.LastError, Does.Contain("No console port named 'nosuch'"));
            Assert.That(c.Run("s370.button 009 eof"), Is.False);
            Assert.That(c.LastError, Does.Contain("has no key named 'eof'"), "the console at 009 has no end-of-file key");
        }

        [Test]
        public void The_ready_and_not_ready_commands_work_the_punch_keys()
        {
            S370MachineBase m = NewMachine();
            m.ConfigureFromArgs(new[] { "--device1=3525:00D:" + Path.Combine(_folder, "pch.txt") });
            ((IProgramLoadable)m).LoadProgram(WaitOnly(), false);
            m.Run(10);
            S370CardPunch3525 punch = (S370CardPunch3525)m.InstalledDevices[1].Device;
            Commands c = new Commands(m);
            // The run-in is over when its device end has come (the start key does nothing while busy).
            for (int i = 0; i < 20 && punch.Busy; i++) m.Run(100_000);
            Assert.That(punch.Ready, Is.True);
            Assert.That(punch.Busy, Is.False);
            Assert.That(c.Run("s370.button 00D not-ready"), Is.True, c.LastError);
            Assert.That(punch.Ready, Is.False);
            Assert.That(c.Run("s370.button 00D ready"), Is.True, c.LastError);
            for (int i = 0; i < 20 && !punch.Ready; i++) m.Run(100_000);
            Assert.That(punch.Ready, Is.True);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>A machine that TearDown disposes.</summary>
        /// <returns>The machine.</returns>
        private S370MachineBase NewMachine()
        {
            System370Machine m = new System370Machine();

            // The tests count machine time in run slices.
            m.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
            _machines.Add(m);
            return m;
        }

        /// <summary>An AWS tape image with one block and a tape mark.</summary>
        /// <param name="name">File name in the test folder.</param>
        /// <returns>The full path.</returns>
        private string NewTape(string name)
        {
            string path = Path.Combine(_folder, name);
            using (AwsTapeImage image = AwsTapeImage.Create(path))
            {
                image.AppendBlock(new byte[] { 0xC1, 0xC2, 0xC3 });
                image.AppendTapeMark();
            }

            return path;
        }

        /// <summary>An empty one-cylinder CKD image.</summary>
        /// <param name="model">The device model, such as 3350.</param>
        /// <param name="name">File name in the test folder.</param>
        /// <returns>The full path.</returns>
        private string NewImage(string model, string name)
        {
            string path = Path.Combine(_folder, name);
            using CkdImage image = CkdImage.Create(path, CkdDeviceTable.FindByName(model), CkdImageFormat.Plain, 1, CkdCompression.None, "TEST");
            return path;
        }

        /// <summary>A program that only waits, enabled for I/O.</summary>
        /// <returns>The storage image.</returns>
        private static byte[] WaitOnly()
        {
            byte[] image = new byte[0x300];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 0x200, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0xFE, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            return image;
        }

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);

        /// <summary>The s370 command module behind a dispatcher, as both hosts run it.</summary>
        private sealed class Commands
        {
            private readonly CommandDispatcher _dispatcher;
            private readonly RecordingContext _ctx;

            public Commands(S370MachineBase m)
            {
                CommandRegistry registry = new CommandRegistry();
                registry.AddModule(new S370CommandModule());
                // console.key needs none of the host services.
                registry.AddModule(new RetroCore.Hosting.Machines.Console.ConsoleCommandModule(null!, null!, null!));
                _dispatcher = new CommandDispatcher(registry);
                _ctx = new RecordingContext(m);
                registry.BindContext(_ctx);
            }

            /// <summary>Gets the last error a command wrote, or an empty string.</summary>
            public string LastError => _ctx.Sink.Errors.Count == 0 ? string.Empty : _ctx.Sink.Errors[_ctx.Sink.Errors.Count - 1];

            /// <summary>Run a command line.</summary>
            /// <param name="line">The line.</param>
            /// <returns>True when it succeeded and wrote no error.</returns>
            public bool Run(string line)
            {
                int errors = _ctx.Sink.Errors.Count;
                bool ok = _dispatcher.InvokeText(line, _ctx).Success;
                return ok && _ctx.Sink.Errors.Count == errors;
            }
        }

        /// <summary>A command context with the machine as host, running everything inline.</summary>
        private sealed class RecordingContext : ICommandContext
        {
            public RecordingContext(object host) => Host = host;

            public event ContextChanged? HostChanged;

            public object? Host { get; }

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
