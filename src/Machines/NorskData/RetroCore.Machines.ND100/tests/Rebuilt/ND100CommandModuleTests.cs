//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.NDBus;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100's set-up commands, typed as the lines of the old set-up files are written
    /// (<c>cpu config</c>, <c>device add</c>, <c>tcp start</c>, <c>attach</c>, <c>boot</c> ...).
    /// </summary>
    [TestFixture]
    public sealed class ND100CommandModuleTests
    {
        // The TPE test floppy of the test data folder; it carries a boot strap.
        private const string FloppyImageName = "Nd-210523I01-XX-01D.img";

        private ND100Machine _machine = null!;
        private CommandDispatcher _dispatcher = null!;
        private RecordingContext _ctx = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new ND100CommandModule());
            _dispatcher = new CommandDispatcher(registry);
            _ctx = new RecordingContext(_machine);
            registry.BindContext(_ctx);
        }

        [TearDown]
        public void TearDown()
        {
            TcpServerInfo[] servers = _machine.ConnectionManager.GetTcpServers();
            for (int i = 0; i < servers.Length; i++)
            {
                _machine.ConnectionManager.StopTcpServer(servers[i].Port);
            }
        }

        private bool Run(string line)
        {
            int errors = _ctx.Sink.Errors.Count;
            bool ok = _dispatcher.InvokeText(line, _ctx).Success;
            return ok && _ctx.Sink.Errors.Count == errors;
        }

        private string LastError => _ctx.Sink.Errors.Count == 0 ? string.Empty : _ctx.Sink.Errors[_ctx.Sink.Errors.Count - 1];

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private ND100Machine.MachineHardwareDevice? FindCard(string partOfName)
        {
            ND100Machine.MachineHardwareDevice[] cards = _machine.GetHardwareDevices();
            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i].Name.IndexOf(partOfName, StringComparison.OrdinalIgnoreCase) >= 0) return cards[i];
            }
            return null;
        }

        // ── cpu config / config ─────────────────────────────────────────────

        [Test]
        public void CpuConfig_SetsTheCpuTypeAndMemory_AndBuildsTheCpuAgain()
        {
            CpuBase before = _machine.cpu;

            Assert.That(Run("cpu config --cpu=ND110CX --memory=4096"), Is.True, LastError);

            Assert.That(_machine.GetCpuConfigValue("cpu"), Is.EqualTo("ND110CX"));
            Assert.That(_machine.GetCpuConfigValue("memory"), Is.EqualTo("4096"));
            Assert.That(_machine.cpu, Is.Not.SameAs(before), "the CPU is built again");
            Assert.That(((CpuND100)_machine.cpu).cpuType, Is.EqualTo(CpuND100.CpuType.ND110CX));
            Assert.That(_ctx.Sink.Lines, Does.Contain("CPU configuration applied successfully"));
        }

        [Test]
        public void CpuConfig_WithAValueTheMachineDoesNotTake_SaysWhichItTakes_AndChangesNothing()
        {
            string before = _machine.GetCpuConfigValue("cpu");
            CpuBase cpuBefore = _machine.cpu;

            Assert.That(Run("cpu config --cpu=PDP11"), Is.False);

            Assert.That(LastError, Does.Contain("Invalid value 'PDP11' for 'cpu'"));
            Assert.That(LastError, Does.Contain("ND100CX"));
            Assert.That(_machine.GetCpuConfigValue("cpu"), Is.EqualTo(before));
            Assert.That(_machine.cpu, Is.SameAs(cpuBefore));
        }

        [Test]
        public void CpuConfig_WithANameTheMachineDoesNotHave_IsAnError()
        {
            Assert.That(Run("cpu config --colour=blue"), Is.False);
            Assert.That(LastError, Is.EqualTo("Unknown config key 'colour'"));
        }

        [Test]
        public void CpuConfig_WithNothing_ListsEverySettingWithItsValue()
        {
            Assert.That(Run("cpu config"), Is.True, LastError);

            string[] keys = _machine.GetCpuConfigKeys();
            Assert.That(_ctx.Sink.Lines.Count, Is.EqualTo(keys.Length));
            Assert.That(_ctx.Sink.Lines[0], Does.StartWith("  --cpu=" + _machine.GetCpuConfigValue("cpu")));
        }

        [Test]
        public void Config_SetsOneSetting_ShowsIt_AndRefusesANameItDoesNotHave()
        {
            Assert.That(Run("config sintran K"), Is.True, LastError);
            Assert.That(_machine.GetCpuConfigValue("sintran"), Is.EqualTo("K"));

            Assert.That(Run("config sintran"), Is.True, LastError);
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("sintran = K"));

            Assert.That(Run("config nosuchthing 1"), Is.False);
            Assert.That(LastError, Does.Contain("no setting 'nosuchthing'"));
        }

        // ── device add / tcp ────────────────────────────────────────────────

        [Test]
        public void DeviceAdd_PutsATerminalCardInTheMachine_WithItsLineSpeed()
        {
            int port = FreePort();
            Assert.That(Run("tcp start " + port), Is.True, LastError);
            int cardsBefore = _machine.GetHardwareDevices().Length;

            Assert.That(Run("device add TERM 8 --port=" + port + " --baud=1200 --txfifo=64"), Is.True, LastError);

            Assert.That(_machine.GetHardwareDevices().Length, Is.EqualTo(cardsBefore + 1));
            NDBusTerminal? terminal = null;
            var devices = _machine.systemBus?.GetIODevices16();
            Assert.That(devices, Is.Not.Null);
            for (int i = 0; i < devices!.Count; i++)
            {
                if (devices[i] is NDBusTerminal t && t.BaudRate == 1200) terminal = t;
            }
            Assert.That(terminal, Is.Not.Null, "a terminal card with the line speed asked for");
            Assert.That(terminal!.TransmitFifoSize, Is.EqualTo(64));
            Assert.That(_machine.ConnectionManager.GetTcpServers()[0].AssignedDeviceCount, Is.EqualTo(1), "the card is on the TCP port");
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Does.StartWith("Added: "));
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Does.EndWith(" port=" + port + ")"));
        }

        [Test]
        public void DeviceAdd_RefusesWhatItCannotDo_AndAddsNoCard()
        {
            int cardsBefore = _machine.GetHardwareDevices().Length;

            Assert.That(Run("device add NOSUCHCARD 0"), Is.False);
            Assert.That(LastError, Is.EqualTo("Unknown device type 'NOSUCHCARD'"));

            Assert.That(Run("device add TERM five"), Is.False);
            Assert.That(LastError, Does.Contain("Invalid device parameter 'five'"));

            Assert.That(Run("device add TERM 5 --port=70000"), Is.False);
            Assert.That(LastError, Is.EqualTo("Invalid port number '70000'"));

            Assert.That(Run("device add TERM 5 --speed=9600"), Is.False);
            Assert.That(LastError, Does.Contain("does not know the option '--speed=9600'"));

            Assert.That(Run("device add HDLC 2 --connect=nocolon"), Is.False);
            Assert.That(LastError, Does.Contain("Invalid connect endpoint 'nocolon'"));

            Assert.That(Run("device add ETH 0 --net=select"), Is.False);
            Assert.That(LastError, Does.Contain("--net=select"));

            Assert.That(_machine.GetHardwareDevices().Length, Is.EqualTo(cardsBefore));
        }

        [Test]
        public void TcpStart_OpensThePort_AndTheSecondStartOnItIsAnError()
        {
            int port = FreePort();

            Assert.That(Run("tcp start " + port + " --name=Lines"), Is.True, LastError);

            Assert.That(_machine.ConnectionManager.GetTcpServers().Length, Is.EqualTo(1));
            Assert.That(_machine.ConnectionManager.GetTcpServers()[0].Port, Is.EqualTo(port));
            Assert.That(_machine.ConnectionManager.GetTcpServers()[0].Name, Is.EqualTo("Lines"));
            using (TcpClient client = new TcpClient())
            {
                client.Connect(IPAddress.Loopback, port);
                Assert.That(client.Connected, Is.True);
            }

            Assert.That(Run("tcp start " + port), Is.False);
            Assert.That(LastError, Does.Contain("Failed to start TCP server on port " + port));
            Assert.That(Run("tcp start 0"), Is.False);
            Assert.That(LastError, Is.EqualTo("Invalid port number '0'"));
        }

        [Test]
        public void TcpConsole_NeedsAStartedServer()
        {
            int port = FreePort();

            Assert.That(Run("tcp console " + port), Is.False);
            Assert.That(LastError, Does.Contain("could not attach the console to port " + port));

            Assert.That(Run("tcp start " + port), Is.True, LastError);
            Assert.That(Run("tcp console " + port), Is.True, LastError);
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("CONSOLE terminal (IOX 0300) is now reachable on TCP port " + port));
        }

        // ── attach / boot ───────────────────────────────────────────────────

        [Test]
        public void AttachAndBoot_FromTheFloppy_PointTheCpuAtTheBootStrap_AndTakeTheHaltOff()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName);

            // The same done with the machine's own methods on a second machine: the reference.
            ND100Machine reference = new ND100Machine(MachineEnvironment.Test);
            reference.CreateAndRegisterDevice("FX", 0);
            Assert.That(reference.AttachDeviceFile("FD0", image, File.ReadAllBytes(image)), Is.True, reference.LastAttachError);
            int expectedStart = reference.LoadBootStrapperFromDevice("FD0");
            Assert.That(expectedStart, Is.GreaterThanOrEqualTo(0));

            Assert.That(Run("device add FX 0"), Is.True, LastError);
            _machine.cpu.EnterStopMode(StopMode.HALT, "halted for the test");
            _machine.cpu.CpuRegisters.PC = 0x7777;

            Assert.That(Run("attach FD0 " + image), Is.True, LastError);
            Assert.That(Run("boot FD0"), Is.True, LastError);

            Assert.That(_machine.cpu.CpuRegisters.PC, Is.EqualTo((uint)expectedStart));
            Assert.That(_machine.cpu.StopMode & StopMode.HALT, Is.EqualTo(StopMode.NONE), "the halt is off");
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("Bootstrap loaded, PC set to " + expectedStart));

            // The boot strap itself is in memory: the same words as in the reference machine.
            for (uint address = 0; address < 64; address++)
            {
                Assert.That(_machine.mem.Bus.ReadMemory16(address * 2), Is.EqualTo(reference.mem.Bus.ReadMemory16(address * 2)), "word " + address);
            }
        }

        [Test]
        public void Attach_OfAFileThatIsNotThere_SaysWhereItLooked()
        {
            Assert.That(Run("device add FX 0"), Is.True, LastError);
            string missing = Path.Combine(TestContext.CurrentContext.WorkDirectory, "no-such-floppy.img");

            Assert.That(Run("attach FD0 " + missing), Is.False);

            Assert.That(LastError, Is.EqualTo("ATTACH FAILED: file not found: " + missing));
        }

        [Test]
        public void Attach_ToADriveTheMachineDoesNotHave_GivesTheMachinesReason()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName);

            Assert.That(Run("attach XYZ9 " + image), Is.False);

            Assert.That(LastError, Does.StartWith("ATTACH FAILED: '" + image + "' was NOT attached to 'XYZ9'. Reason: "));
            Assert.That(LastError, Does.Contain("no controller matches device 'XYZ9'"));
        }

        [Test]
        public void Boot_WithNothingInTheDrive_IsAnError_AndLeavesTheCpuAlone()
        {
            Assert.That(Run("device add FX 0"), Is.True, LastError);
            _machine.cpu.EnterStopMode(StopMode.HALT, "halted for the test");
            _machine.cpu.CpuRegisters.PC = 0x1234;

            Assert.That(Run("boot FD0"), Is.False);

            Assert.That(LastError, Does.StartWith("BOOT FAILED"));
            Assert.That(_machine.cpu.CpuRegisters.PC, Is.EqualTo(0x1234u));
            Assert.That(_machine.cpu.StopMode & StopMode.HALT, Is.EqualTo(StopMode.HALT));
        }

        // ── bpun ────────────────────────────────────────────────────────────

        // What the file RTCLOCK-TEST.BPUN holds, read out of its bytes by hand: its text part
        // starts at location 160616 (octal); after the "!" come the load address 0, the count
        // 645 words, the words (the first two are 2 and 135152 octal, the last is 0) and the
        // checksum 11372 (octal), which is the sum of the words.
        [Test]
        public void Bpun_PutsTheProgramInMemory_AndSetsTheStartAddress()
        {
            string program = RetroCore.Testing.TestDataFiles.Require("NdBpun", "RTCLOCK-TEST.BPUN");
            _machine.mem.Bus.WriteMemory16(0, 0x5555);
            _machine.mem.Bus.WriteMemory16(2, 0x5555);
            _machine.mem.Bus.WriteMemory16(644 * 2, 0x5555);
            _machine.mem.Bus.WriteMemory16(645 * 2, 0x5555);

            Assert.That(Run("bpun " + program), Is.True, LastError);

            Assert.That(_machine.mem.Bus.ReadMemory16(0), Is.EqualTo(2));
            Assert.That(_machine.mem.Bus.ReadMemory16(2), Is.EqualTo(Convert.ToInt32("135152", 8)));
            Assert.That(_machine.mem.Bus.ReadMemory16(644 * 2), Is.EqualTo(0), "the last word of the program");
            Assert.That(_machine.mem.Bus.ReadMemory16(645 * 2), Is.EqualTo(0x5555), "the word after the program is left alone");
            Assert.That(_machine.cpu.CpuRegisters.PC, Is.EqualTo((uint)Convert.ToInt32("160616", 8)));
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Does.StartWith("BPUN loaded: 645 words at "));
        }

        [Test]
        public void Bpun_OfAFileWithAWrongChecksum_SaysSo()
        {
            string program = RetroCore.Testing.TestDataFiles.Require("NdBpun", "RTCLOCK-TEST.BPUN");
            byte[] bytes = File.ReadAllBytes(program);
            // The checksum is the two bytes after the 645 words; the words start five bytes
            // after the "!" at the end of the text part.
            int mark = Array.IndexOf(bytes, (byte)'!');
            Assert.That(mark, Is.GreaterThan(0));
            bytes[mark + 5 + (645 * 2) + 1] ^= 0x01;
            string damaged = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nd100-bpun-wrong-sum-" + Guid.NewGuid().ToString("N") + ".BPUN");
            File.WriteAllBytes(damaged, bytes);
            try
            {
                Assert.That(Run("bpun " + damaged), Is.False);
                Assert.That(LastError, Does.StartWith("BPUN checksum does not match"));
            }
            finally
            {
                File.Delete(damaged);
            }
        }

        [Test]
        public void Bpun_OfAFileThatIsNotThere_IsAnError_AndLeavesTheCpuAlone()
        {
            _machine.cpu.CpuRegisters.PC = 0x1234;

            string missing = Path.Combine(TestContext.CurrentContext.WorkDirectory, "no-such.BPUN");

            Assert.That(Run("bpun " + missing), Is.False);

            Assert.That(LastError, Is.EqualTo("BPUN load failed: file not found: " + missing));
            Assert.That(_machine.cpu.CpuRegisters.PC, Is.EqualTo(0x1234u));
        }

        // ── show config, and the two spellings ──────────────────────────────

        [Test]
        public void ShowConfig_ListsTheCpuSettings_TheTcpServer_AndTheCards()
        {
            int port = FreePort();
            Assert.That(Run("tcp start " + port), Is.True, LastError);
            Assert.That(Run("device add SMD 0"), Is.True, LastError);
            _ctx.Sink.Lines.Clear();

            Assert.That(Run("show config"), Is.True, LastError);

            Assert.That(_ctx.Sink.Lines, Does.Contain("  cpu: " + _machine.GetCpuConfigValue("cpu")));
            Assert.That(_ctx.Sink.Lines, Has.Some.StartsWith("TCP: port " + port + " ("));
            Assert.That(_ctx.Sink.Lines, Does.Contain("Devices:"));
            ND100Machine.MachineHardwareDevice[] cards = _machine.GetHardwareDevices();
            Assert.That(_ctx.Sink.Lines, Has.Some.Contains(cards[cards.Length - 1].Name.Length > 28 ? cards[cards.Length - 1].Name.Substring(0, 25) : cards[cards.Length - 1].Name));
        }

        [Test]
        public void TheCommandsAlsoAnswerToTheirOwnNames()
        {
            Assert.That(Run("nd100.config sintran L"), Is.True, LastError);
            Assert.That(_machine.GetCpuConfigValue("sintran"), Is.EqualTo("L"));
            Assert.That(Run("nd100.cpu-config --cpu=ND120CX"), Is.True, LastError);
            Assert.That(_machine.GetCpuConfigValue("cpu"), Is.EqualTo("ND120CX"));
            Assert.That(Run("nd100.device-add FX 0"), Is.True, LastError);
            Assert.That(Run("nd100.show-config"), Is.True, LastError);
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

        /// <summary>Keeps the lines and errors the commands write.</summary>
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
