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
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols;
using RetroCore.Debugger.Symbols.Internal;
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

            Assert.That(Run("device.add TERM 8 --port=" + port + " --baud=1200 --txfifo=64"), Is.True, LastError);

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

            Assert.That(Run("device.add NOSUCHCARD 0"), Is.False);
            Assert.That(LastError, Is.EqualTo("Unknown device type 'NOSUCHCARD'"));

            Assert.That(Run("device.add TERM five"), Is.False);
            Assert.That(LastError, Does.Contain("Invalid device parameter 'five'"));

            Assert.That(Run("device.add TERM 5 --port=70000"), Is.False);
            Assert.That(LastError, Is.EqualTo("Invalid port number '70000'"));

            Assert.That(Run("device.add TERM 5 --speed=9600"), Is.False);
            Assert.That(LastError, Does.Contain("does not know the option '--speed=9600'"));

            Assert.That(Run("device.add HDLC 2 --connect=nocolon"), Is.False);
            Assert.That(LastError, Does.Contain("Invalid connect endpoint 'nocolon'"));

            Assert.That(Run("device.add ETH 0 --net=select"), Is.False);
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

            Assert.That(Run("device.add FX 0"), Is.True, LastError);
            _machine.cpu.EnterStopMode(StopMode.HALT, "halted for the test");
            _machine.cpu.CpuRegisters.PC = 0x7777;

            Assert.That(Run("device.attach FD0 " + image), Is.True, LastError);
            Assert.That(Run("device.boot FD0"), Is.True, LastError);

            Assert.That(_machine.cpu.CpuRegisters.PC, Is.EqualTo((uint)expectedStart));
            Assert.That(_machine.cpu.StopMode & StopMode.HALT, Is.EqualTo(StopMode.NONE), "the halt is off");
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("Booting from FD0."));

            // The boot strap itself is in memory: the same words as in the reference machine.
            for (uint address = 0; address < 64; address++)
            {
                Assert.That(_machine.mem.Bus.ReadMemory16(address * 2), Is.EqualTo(reference.mem.Bus.ReadMemory16(address * 2)), "word " + address);
            }
        }

        [Test]
        public void Attach_OfAFileThatIsNotThere_SaysWhereItLooked()
        {
            Assert.That(Run("device.add FX 0"), Is.True, LastError);
            string missing = Path.Combine(TestContext.CurrentContext.WorkDirectory, "no-such-floppy.img");

            Assert.That(Run("device.attach FD0 " + missing), Is.False);

            Assert.That(LastError, Is.EqualTo("ATTACH FAILED: file not found: " + missing));
        }

        [Test]
        public void Attach_ToADriveTheMachineDoesNotHave_GivesTheMachinesReason()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName);

            Assert.That(Run("device.attach XYZ9 " + image), Is.False);

            Assert.That(LastError, Does.StartWith("ATTACH FAILED: '" + image + "' was NOT attached to 'XYZ9'. Reason: "));
            Assert.That(LastError, Does.Contain("no controller matches device 'XYZ9'"));
        }

        [Test]
        public void Boot_WithNothingInTheDrive_IsAnError_AndLeavesTheCpuAlone()
        {
            Assert.That(Run("device.add FX 0"), Is.True, LastError);
            _machine.cpu.EnterStopMode(StopMode.HALT, "halted for the test");
            _machine.cpu.CpuRegisters.PC = 0x1234;

            Assert.That(Run("device.boot FD0"), Is.False);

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

        // ── console ─────────────────────────────────────────────────────────

        // The operator console is terminal 1: its card answers at I/O addresses 300 to 307
        // (octal); a write to 305 prints a character, a read of 300 takes a typed key.
        private void ConsolePrints(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(_machine.mem.WriteIOWord((uint)Convert.ToInt32("305", 8), text[i]), Is.True);
            }
        }

        private string TakeTypedKeys(int count)
        {
            NDBusTerminal console = _machine.mem.DefaultConsoleTerminal;
            char[] keys = new char[count];
            for (int i = 0; i < count; i++)
            {
                // A key reaches the card's data register at the speed of the line, so the
                // machine's clock is run until the card says a character is ready (bit 3 of its
                // receiver status).
                int ticks = 0;
                while ((console.DiagReceiverStatus & 0x08) == 0)
                {
                    Assert.That(ticks, Is.LessThan(50_000_000), "key " + i + " never got to the card's data register");
                    _machine.DeviceScheduler!.ProcessTicks(1000);
                    ticks += 1000;
                }

                Assert.That(_machine.mem.ReadIOWord((uint)Convert.ToInt32("300", 8), out ushort key), Is.True);
                keys[i] = (char)key;
            }

            return new string(keys);
        }

        [Test]
        public void ConsoleSend_TypesTheTextAtTheConsole_WithItsBackslashForms_AndEvenParity()
        {
            NDBusTerminal console = _machine.mem.DefaultConsoleTerminal;
            long before = console.DiagKeysQueuedTotal;
            // The line is set as SINTRAN sets it: 8 data bits (bits 11 and 12 of the receiver
            // control word at 303 are 0), device active (bit 2). At 7 bits the card would cut
            // the parity bit off again.
            Assert.That(_machine.mem.WriteIOWord((uint)Convert.ToInt32("303", 8), 0x0004), Is.True);
            Assert.That(console.DiagCharacterLength, Is.EqualTo(8));

            Assert.That(Run(@"console send \eSY\r\r"), Is.True, LastError);

            Assert.That(console.DiagKeysQueuedTotal - before, Is.EqualTo(5));
            // ESC (0x1B), S (0x53) and Y (0x59) have an even number of 1-bits and come as they
            // are; CR (0x0D) has three, so it comes with bit 7 set: 0x8D.
            Assert.That(TakeTypedKeys(5), Is.EqualTo("\x1BSY\x8D\x8D"));
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console send: 5 character(s) typed at the console."));
        }

        [Test]
        public void ConsoleSend_TakesOneLayerOfQuotesOff_AndRefusesNothing()
        {
            NDBusTerminal console = _machine.mem.DefaultConsoleTerminal;
            long before = console.DiagKeysQueuedTotal;

            Assert.That(Run("console send \"A B\""), Is.True, LastError);
            Assert.That(console.DiagKeysQueuedTotal - before, Is.EqualTo(3));

            Assert.That(Run("console send"), Is.False);
            Assert.That(LastError, Is.EqualTo("console send: nothing to send."));
        }

        [Test]
        public void ConsoleTail_ShowsWhatTheConsolePrinted_SinceTheFirstConsoleCommand()
        {
            Assert.That(Run("nd100.console-tail"), Is.True, LastError);
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console tail: nothing recorded yet (recording starts at the first console command)."));

            ConsolePrints("TPE>HELLO");

            Assert.That(Run("nd100.console-tail"), Is.True, LastError);
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("TPE>HELLO"));
            Assert.That(Run("nd100.console-tail 5"), Is.True, LastError);
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("HELLO"));
        }

        [Test]
        public void ConsoleWait_SeesATextTheConsolePrinted_AndSaysWhatWasThereWhenTheTimeIsUp()
        {
            _ctx.OnMachineThread = false;
            Assert.That(Run("nd100.console-tail"), Is.True, LastError);
            ConsolePrints("SINTRAN III RUNNING\r\n");

            Assert.That(Run("nd100.console-wait sintran iii running 30000"), Is.True, LastError);
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console wait: saw sintran iii running"));

            Assert.That(Run("nd100.console-wait \"ENTER\" 30"), Is.False);
            Assert.That(LastError, Is.EqualTo("console wait: TIMED OUT after 30 ms waiting for ENTER"));
            Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console tail: SINTRAN III RUNNING<CR>\n"));

            Assert.That(Run("nd100.console-wait"), Is.False);
            Assert.That(LastError, Is.EqualTo("console wait: no text to wait for."));
        }

        [Test]
        public void ConsoleWait_OnTheMachinesOwnThread_IsRefused()
        {
            Assert.That(Run("nd100.console-wait TPE> 30"), Is.False);

            Assert.That(LastError, Is.EqualTo("console wait cannot wait here: the machine stands still until this command is done."));
        }

        [Test]
        public void ConsoleLog_CopiesWhatTheConsolePrintsToAFile_UntilItIsSwitchedOff()
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nd100-console-cmd-" + Guid.NewGuid().ToString("N") + ".log");
            try
            {
                Assert.That(Run("nd100.console-log"), Is.True, LastError);
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console log: off. Use 'console log FILE' to start."));
                Assert.That(Run("nd100.console-log off"), Is.True, LastError);
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console log: was not on."));

                Assert.That(Run("nd100.console-log " + file), Is.True, LastError);
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console log: writing console output to " + file));
                Assert.That(Run("nd100.console-log"), Is.True, LastError);
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console log: writing to " + file));

                ConsolePrints("TPE>\r\n");
                Assert.That(Run("nd100.console-log OFF"), Is.True, LastError);
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("console log: closed " + file));
                ConsolePrints("NOT IN THE FILE\r\n");

                string[] lines = File.ReadAllLines(file);
                Assert.That(lines.Length, Is.EqualTo(3));
                Assert.That(lines[0], Does.Match(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}\] ---- console log started ----$"));
                Assert.That(lines[1], Does.Match(@"^\[\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}\] TPE>$"));
                Assert.That(lines[2], Does.EndWith("] ---- console log stopped ----"));
            }
            finally
            {
                ND100CommandModule.ConsoleRecorderOf(_machine).StopLog();
                File.Delete(file);
            }
        }

        [Test]
        public void ConsoleLog_ToAPlaceThatIsNotThere_IsAnError()
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "no-such-folder-" + Guid.NewGuid().ToString("N"), "console.log");

            Assert.That(Run("nd100.console-log " + file), Is.False);

            Assert.That(LastError, Does.StartWith("console log: cannot open " + file + ": "));
            Assert.That(ND100CommandModule.ConsoleRecorderOf(_machine).LogPath, Is.Null);
        }

        // The login waits in real time as the old one did: three seconds after SINTRAN says it
        // runs, two after SET-AVAILABLE. Two logins, one after the other (two at once would
        // type from two threads into one console), so this test takes ten seconds.
        [Test]
        public void ConsoleAutoLogin_LogsInAsSystem_OrAsTheUserNamed_AndTypesAtTheConsole()
        {
            const string Sent = "console autologin: SET-AVAILABLE sent - telnet terminals should now accept logins.";
            NDBusTerminal console = _machine.mem.DefaultConsoleTerminal;
            Assert.That(Run("nd100.console-tail"), Is.True, LastError);
            ConsolePrints("SINTRAN III RUNNING\r\nENTER \r\n@");
            long before = console.DiagKeysQueuedTotal;

            Assert.That(Run("console autologin"), Is.True, LastError);
            Assert.That(_ctx.Sink.Contains("console autologin: armed for user SYSTEM; will log in and run SET-AVAILABLE once SINTRAN is up."), Is.True);
            Assert.That(_ctx.Sink.WaitFor(Sent, 1, 120_000), Is.True);
            // ESC, the user name with two returns, SET-AVAILABLE with one: 1 + 8 + 14 keys.
            Assert.That(console.DiagKeysQueuedTotal - before, Is.EqualTo(23));

            Assert.That(Run("console autologin OPERATOR"), Is.True, LastError);
            Assert.That(_ctx.Sink.Contains("console autologin: armed for user OPERATOR; will log in and run SET-AVAILABLE once SINTRAN is up."), Is.True);
            Assert.That(_ctx.Sink.WaitFor(Sent, 2, 120_000), Is.True);
            // 1 + 10 + 14 keys more.
            Assert.That(console.DiagKeysQueuedTotal - before, Is.EqualTo(23 + 25));
        }

        [Test]
        public void Console_AlsoAnswersToItsOwnNames_AndListsItsCommands()
        {
            Assert.That(Run("console"), Is.True, LastError);
            Assert.That(_ctx.Sink.Contains("console wait TEXT [ms] - wait for TEXT to appear (default 60000 ms)"), Is.True);

            NDBusTerminal console = _machine.mem.DefaultConsoleTerminal;
            long before = console.DiagKeysQueuedTotal;
            Assert.That(Run("nd100.console-send AB"), Is.True, LastError);
            Assert.That(console.DiagKeysQueuedTotal - before, Is.EqualTo(2));
            Assert.That(Run("nd100.console-tail"), Is.True, LastError);
            Assert.That(Run("nd100.console-log"), Is.True, LastError);
            Assert.That(Run("nd100.console"), Is.True, LastError);
        }

        // ── DebugTrace, SetLogID, LoadSym ───────────────────────────────────

        // The numbers after DEBUGTRACE as the old program counted them: 0 nowhere, 1 console,
        // 2 trace, 3 event, 4 file, 5 NATS. "DEBUGTRACE 2 5" is the line of the old set-up files.
        [TestCase("DEBUGTRACE 2 5", Logger.LogLevel.Device, Logger.LogDestination.Nats)]
        [TestCase("debugtrace 2 4", Logger.LogLevel.Device, Logger.LogDestination.File)]
        [TestCase("debugtrace 0 3", Logger.LogLevel.Opcodes, Logger.LogDestination.Event)]
        [TestCase("debugtrace 1 2", Logger.LogLevel.CPU, Logger.LogDestination.Trace)]
        [TestCase("DebugTrace 2 1", Logger.LogLevel.Device, Logger.LogDestination.Console)]
        [TestCase("debugtrace 7 0", Logger.LogLevel.Warning, Logger.LogDestination.Disabled)]
        [TestCase("debugtrace 3", Logger.LogLevel.Machine, Logger.LogDestination.Trace)]
        [TestCase("nd100.debug-trace 6 5", Logger.LogLevel.Information, Logger.LogDestination.Nats)]
        public void DebugTrace_SetsTheLogLevel_AndWhereTheLogGoes_ByTheOldNumbers(string line, Logger.LogLevel level, Logger.LogDestination destination)
        {
            Logger.LogLevel levelBefore = Logger.GetLogLevel();
            Logger.LogDestination destinationBefore = Logger.GetDestination();
            try
            {
                Logger.SetLogLevel(Logger.LogLevel.Fatal);
                Logger.SetDestination(Logger.LogDestination.Console | Logger.LogDestination.Event);

                Assert.That(Run(line), Is.True, LastError);

                Assert.That(Logger.GetLogLevel(), Is.EqualTo(level));
                Assert.That(Logger.GetDestination(), Is.EqualTo(destination));
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("Enabled TRACE logging. Level = " + level + " Destination = " + destination));
            }
            finally
            {
                Logger.SetLogLevel(levelBefore);
                Logger.SetDestination(destinationBefore);
            }
        }

        [Test]
        public void DebugTrace_WithNoNumbers_SendsTheLogToTrace_AndLeavesTheLevel()
        {
            Logger.LogLevel levelBefore = Logger.GetLogLevel();
            Logger.LogDestination destinationBefore = Logger.GetDestination();
            try
            {
                Logger.SetLogLevel(Logger.LogLevel.Error);
                Logger.SetDestination(Logger.LogDestination.Console);

                Assert.That(Run("debugtrace"), Is.True, LastError);

                Assert.That(Logger.GetLogLevel(), Is.EqualTo(Logger.LogLevel.Error));
                Assert.That(Logger.GetDestination(), Is.EqualTo(Logger.LogDestination.Trace));
            }
            finally
            {
                Logger.SetLogLevel(levelBefore);
                Logger.SetDestination(destinationBefore);
            }
        }

        [TestCase("debugtrace 12 5", "DebugTrace: the log level is a number from 0 to 9, not '12'")]
        [TestCase("debugtrace x 5", "DebugTrace: the log level is a number from 0 to 9, not 'x'")]
        [TestCase("debugtrace 2 6", "DebugTrace: where the log goes is a number from 0 to 5 (0 nowhere, 1 console, 2 trace, 3 event, 4 file, 5 NATS), not '6'")]
        public void DebugTrace_WithANumberOutsideItsList_IsAnError_AndChangesNothing(string line, string error)
        {
            Logger.LogLevel levelBefore = Logger.GetLogLevel();
            Logger.LogDestination destinationBefore = Logger.GetDestination();
            try
            {
                Logger.SetLogLevel(Logger.LogLevel.Error);
                Logger.SetDestination(Logger.LogDestination.Console);

                Assert.That(Run(line), Is.False);

                Assert.That(LastError, Is.EqualTo(error));
                Assert.That(Logger.GetLogLevel(), Is.EqualTo(Logger.LogLevel.Error));
                Assert.That(Logger.GetDestination(), Is.EqualTo(Logger.LogDestination.Console));
            }
            finally
            {
                Logger.SetLogLevel(levelBefore);
                Logger.SetDestination(destinationBefore);
            }
        }

        // ---- device types, device remove: the old words beside "device.add" ----

        [Test]
        public void DeviceTypes_ListsEveryCardTypeDeviceAddTakes_AsTheOldCommandDid()
        {
            Assert.That(Run("device.types"), Is.True, LastError);

            string rule = new string('─', 70);
            Assert.That(_ctx.Sink.Lines[0], Is.EqualTo(""));
            Assert.That(_ctx.Sink.Lines[1], Is.EqualTo("Available Device Types for ND-100:"));
            Assert.That(_ctx.Sink.Lines[2], Is.EqualTo(rule));
            Assert.That(_ctx.Sink.Lines[3], Is.EqualTo("Type       Description                                            "));
            Assert.That(_ctx.Sink.Lines[4], Is.EqualTo(rule));
            Assert.That(_ctx.Sink.Lines[5], Is.EqualTo("TERM       Terminal (--port=PORT for TCP, --baud=, --txfifo=, --rxfifo=)"));
            Assert.That(_ctx.Sink.Lines[6], Is.EqualTo("FD         Floppy PIO controller (360KB)                          "));
            Assert.That(_ctx.Sink.Lines[20], Is.EqualTo("ND5000     Octobus/MPM interface (PCB 3096/3109)                  "));
            Assert.That(_ctx.Sink.Lines[21], Is.EqualTo(rule));
            Assert.That(_ctx.Sink.Lines[23], Is.EqualTo("Terminal: device.add TERM <n> [--port=PORT] [--baud=BPS] [--txfifo=N] [--rxfifo=N]"));
            Assert.That(_ctx.Sink.Lines[24], Is.EqualTo("HDLC:    device.add HDLC <n> --listen=PORT | --connect=host:port"));
            Assert.That(_ctx.Sink.Lines[25], Is.EqualTo("Other:   device.add <type> <param>"));
            Assert.That(_ctx.Sink.Lines.Count, Is.EqualTo(27));

            // The sixteen types, in the old order.
            string[] types = { "TERM", "FD", "FX", "ECC", "SMD", "SMD-15", "HD", "HAWK", "SCSI", "PT", "PTW", "SYNCMODEM", "ETH", "HDLC", "ND500", "ND5000" };
            for (int i = 0; i < types.Length; i++)
            {
                Assert.That(_ctx.Sink.Lines[5 + i], Does.StartWith(types[i].PadRight(11)), "line " + i);
            }
        }

        [Test]
        public void DeviceTypes_NeedsNoMachine()
        {
            RecordingContext noMachine = new RecordingContext(new object());

            Assert.That(_dispatcher.InvokeText("device.types", noMachine).Success, Is.True);

            Assert.That(noMachine.Sink.Errors, Is.Empty);
            Assert.That(noMachine.Sink.Lines.Count, Is.EqualTo(27));
        }

        [Test]
        public void DeviceRemove_WithANumber_SaysCardsCannotBeTakenOut_AndTakesNoneOut()
        {
            Assert.That(Run("device.add FX 0"), Is.True, LastError);
            int cards = _machine.GetHardwareDevices().Length;

            Assert.That(Run("device.remove 0"), Is.False);

            Assert.That(_ctx.Sink.Errors, Is.EqualTo(new[]
            {
                "Device removal is not yet implemented",
                "Devices can only be added, not removed at runtime",
            }));
            Assert.That(_machine.GetHardwareDevices().Length, Is.EqualTo(cards));
        }

        [Test]
        public void DeviceRemove_WithNoNumber_ShowsHowToUseIt()
        {
            Assert.That(Run("device.remove"), Is.False);

            Assert.That(_ctx.Sink.Errors, Is.EqualTo(new[]
            {
                "Usage: device.remove <index>",
                "Use 'device.list' to see device indices",
            }));
        }

        // ---- charset: the national letters of the local console ----
        // The old CHARSET command. Norwegian is NS 4551: the positions of [ \ ] { | } carry
        // the letters Æ Ø Å æ ø å.

        [Test]
        public void Charset_WithNoWord_ShowsTheVariantAndTheLettersItPutsInPlaceOfAsciiSigns()
        {
            Assert.That(_machine.ConsoleCharset, Is.EqualTo(Nd100Charset.Norwegian), "a new machine stands on Norwegian");

            Assert.That(Run("charset"), Is.True, LastError);

            Assert.That(_ctx.Sink.Lines[0], Is.EqualTo("ND-100 local console character set: Norwegian"));
            Assert.That(_ctx.Sink.Lines[1], Is.EqualTo("  (local screen + keyboard only — telnet/TCP stays raw 7-bit)"));
            Assert.That(_ctx.Sink.Lines[2], Is.EqualTo("   7-bit  glyph  letter"));
            Assert.That(_ctx.Sink.Lines, Does.Contain("    0x5B    [      Æ"));
            Assert.That(_ctx.Sink.Lines, Does.Contain("    0x5C    \\      Ø"));
            Assert.That(_ctx.Sink.Lines, Does.Contain("    0x5D    ]      Å"));
            Assert.That(_ctx.Sink.Lines, Does.Contain("    0x7B    {      æ"));
            Assert.That(_ctx.Sink.Lines, Does.Contain("    0x7C    |      ø"));
            Assert.That(_ctx.Sink.Lines, Does.Contain("    0x7D    }      å"));

            // One line for each position the variant changes, and no line for any other.
            int changed = 0;
            for (int b = 0; b < 0x80; b++)
            {
                if (Nd100NationalCharset.SevenBitToDisplay((char)b, Nd100Charset.Norwegian) != (char)b) changed++;
            }

            Assert.That(_ctx.Sink.Lines.Count, Is.EqualTo(3 + changed));
            Assert.That(_machine.ConsoleCharset, Is.EqualTo(Nd100Charset.Norwegian), "asking changes nothing");
        }

        [TestCase("charset se", Nd100Charset.Swedish, "Swedish")]
        [TestCase("charset SE", Nd100Charset.Swedish, "Swedish")]
        [TestCase("charset swedish", Nd100Charset.Swedish, "Swedish")]
        [TestCase("charset de", Nd100Charset.German, "German")]
        [TestCase("charset off", Nd100Charset.Off, "Off")]
        [TestCase("charset ascii", Nd100Charset.Off, "Off")]
        [TestCase("nd100.charset de", Nd100Charset.German, "German")]
        public void Charset_WithAWord_SelectsThatVariantAndShowsIt(string line, Nd100Charset expected, string name)
        {
            Assert.That(Run(line), Is.True, LastError);

            Assert.That(_machine.ConsoleCharset, Is.EqualTo(expected));
            Assert.That(_ctx.Sink.Lines[0], Is.EqualTo("Local console character set = " + name));
            Assert.That(_ctx.Sink.Lines[1], Is.EqualTo("ND-100 local console character set: " + name));
        }

        [Test]
        public void Charset_No_AfterAnother_GoesBackToNorwegian()
        {
            Assert.That(Run("charset de"), Is.True, LastError);
            Assert.That(Run("charset no"), Is.True, LastError);

            Assert.That(_machine.ConsoleCharset, Is.EqualTo(Nd100Charset.Norwegian));
        }

        [Test]
        public void Charset_Off_SaysTheSignsStayAsTheyAre_AndShowsNoTable()
        {
            Assert.That(Run("charset off"), Is.True, LastError);

            Assert.That(_ctx.Sink.Lines, Does.Contain("  ASCII passthrough — '[ \\ ] ^ { | } ~ @' stay literal."));
            Assert.That(_ctx.Sink.Lines, Does.Not.Contain("   7-bit  glyph  letter"));
            Assert.That(_ctx.Sink.Lines.Count, Is.EqualTo(4));
        }

        [Test]
        public void Charset_WithAWordThatIsNoVariant_IsAnError_AndChangesNothing()
        {
            Assert.That(Run("charset klingon"), Is.False);

            Assert.That(_ctx.Sink.Errors, Is.EqualTo(new[]
            {
                "charset: unknown character set 'klingon'",
                "Valid: off (none/ascii), no (norwegian/norsk/dk/danish),",
                "       se (swedish/fi/finnish), de (german)",
            }));
            Assert.That(_ctx.Sink.Lines, Is.Empty);
            Assert.That(_machine.ConsoleCharset, Is.EqualTo(Nd100Charset.Norwegian));
        }

        [Test]
        public void SetLogId_PutsTheTextInCapitalsInFrontOfEveryLogLine()
        {
            Logger.LogLevel levelBefore = Logger.GetLogLevel();
            Logger.LogDestination destinationBefore = Logger.GetDestination();
            LineKeeper keeper = new LineKeeper();
            System.Diagnostics.Trace.Listeners.Add(keeper);
            try
            {
                Logger.SetLogLevel(Logger.LogLevel.Information);
                Logger.SetDestination(Logger.LogDestination.Trace);

                Assert.That(Run("SetLogID d103"), Is.True, LastError);
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("Set log ID to D103"));
                Logger.Log("nd100 log id test line", Logger.LogLevel.Error);

                string? logged = keeper.LineWith("nd100 log id test line");
                Assert.That(logged, Is.Not.Null);
                Assert.That(logged, Does.StartWith("[ID:D103] ["));

                Assert.That(Run("setlogid"), Is.False);
                Assert.That(LastError, Is.EqualTo("SetLogID <ID> - set log ID to identify this log"));
            }
            finally
            {
                System.Diagnostics.Trace.Listeners.Remove(keeper);
                Logger.SetLogID(string.Empty);
                Logger.SetLogLevel(levelBefore);
                Logger.SetDestination(destinationBefore);
            }
        }

        [Test]
        public void LoadSym_ReadsNameAndAddressLines_IntoTheCpusSymbols()
        {
            Numeric.NumericPresentation before = Numeric.currentNumericPresentation;
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nd100-symbols-" + Guid.NewGuid().ToString("N") + ".txt");
            // Five lines: two good ones (the second with spaces and a second "="), one without
            // "=", one whose address is not a number, one whose address is 0.
            File.WriteAllLines(file, new[] { "START=1000", " SECOND = 2000 = junk", "no equals sign here", "BAD=xyz", "ZERO=0" });
            try
            {
                Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
                Assert.That(_machine.cpu.SymbolProvider, Is.Null);

                Assert.That(Run("loadsym " + file), Is.False, "two lines could not be added, and that is told as an error");

                Assert.That(LastError, Is.EqualTo("LOADSYM: 2 lines not added: their address could not be read, or is 0"));
                Assert.That(_ctx.Sink.Lines, Does.Contain("Loading symbols from file: '" + file + "'"));
                Assert.That(_ctx.Sink.Lines[_ctx.Sink.Lines.Count - 1], Is.EqualTo("Added 2 symbols"));
                ISymbolProvider symbols = _machine.cpu.SymbolProvider!;
                Assert.That(symbols.EnumerateSymbols().Count, Is.EqualTo(2));
                Assert.That(symbols.TryResolveExactAddress((uint)Convert.ToInt32("1000", 8), out SymbolEntry start), Is.True);
                Assert.That(start.Name, Is.EqualTo("START"));
                Assert.That(symbols.TryResolveExactAddress((uint)Convert.ToInt32("2000", 8), out SymbolEntry second), Is.True);
                Assert.That(second.Name, Is.EqualTo("SECOND"));

                // A second list is added to the first.
                File.WriteAllLines(file, new[] { "THIRD=3000" });
                Assert.That(Run("LOADSYM \"" + file + "\""), Is.True, LastError);
                Assert.That(symbols.EnumerateSymbols().Count, Is.EqualTo(3));
                Assert.That(_machine.cpu.SymbolProvider, Is.SameAs(symbols));
            }
            finally
            {
                Numeric.currentNumericPresentation = before;
                File.Delete(file);
            }
        }

        [Test]
        public void LoadSym_OfAFileThatIsNotThere_OrWithNoFile_IsAnError()
        {
            string missing = Path.Combine(TestContext.CurrentContext.WorkDirectory, "no-such-symbols.txt");

            Assert.That(Run("loadsym " + missing), Is.False);
            Assert.That(LastError, Is.EqualTo("File " + missing + " doesnt exist!"));
            Assert.That(_machine.cpu.SymbolProvider, Is.Null);

            Assert.That(Run("loadsym"), Is.False);
            Assert.That(LastError, Is.EqualTo("Usage: LOADSYM <filename>"));
        }

        [Test]
        public void LoadSym_WhenTheCpusSymbolsCannotBeAddedTo_IsAnError()
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nd100-symbols-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllLines(file, new[] { "START=1000" });
            FixedSymbols fixedSymbols = new FixedSymbols();
            _machine.cpu.SymbolProvider = fixedSymbols;
            try
            {
                Assert.That(Run("loadsym " + file), Is.False);

                Assert.That(LastError, Is.EqualTo("LOADSYM: the CPU's symbols come from Fixed list, which takes no added symbols"));
                Assert.That(_machine.cpu.SymbolProvider, Is.SameAs(fixedSymbols));
            }
            finally
            {
                File.Delete(file);
            }
        }

        // A symbol list that takes no added symbols.
        private sealed class FixedSymbols : FrozenTableSymbolProviderBase
        {
            public FixedSymbols()
                : base(FrozenSymbolTable.Empty, Array.Empty<SymbolModule>(), Array.Empty<SourceFileEntry>())
            {
            }

            public override string Name => "Fixed list";
        }

        // Keeps the lines written to the trace output.
        private sealed class LineKeeper : System.Diagnostics.TraceListener
        {
            private readonly object _lock = new object();
            private readonly List<string> _lines = new List<string>();

            public string? LineWith(string part)
            {
                lock (_lock)
                {
                    for (int i = 0; i < _lines.Count; i++)
                    {
                        if (_lines[i].Contains(part, StringComparison.Ordinal)) return _lines[i];
                    }

                    return null;
                }
            }

            public override void Write(string? message)
            {
            }

            public override void WriteLine(string? message)
            {
                lock (_lock)
                {
                    _lines.Add(message ?? string.Empty);
                }
            }
        }

        // ── show config, and the two spellings ──────────────────────────────

        [Test]
        public void ShowConfig_ListsTheCpuSettings_TheTcpServer_AndTheCards()
        {
            int port = FreePort();
            Assert.That(Run("tcp start " + port), Is.True, LastError);
            Assert.That(Run("device.add SMD 0"), Is.True, LastError);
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
            Assert.That(Run("device.add FX 0"), Is.True, LastError);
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

            // False only in the tests of a command that waits while the machine runs.
            public bool OnMachineThread { get; set; } = true;

            public bool IsOnMachineThread => OnMachineThread;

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
            // The console login writes its lines from a thread of its own, so the lists are
            // locked.
            private readonly object _lock = new object();

            public List<string> Lines { get; } = new List<string>();

            public List<string> Errors { get; } = new List<string>();

            public bool Contains(string line)
            {
                lock (_lock)
                {
                    return Lines.Contains(line);
                }
            }

            // Waits until a line was written a number of times, or the time is up.
            public bool WaitFor(string line, int times, int timeoutMs)
            {
                long deadline = Environment.TickCount64 + timeoutMs;
                lock (_lock)
                {
                    while (true)
                    {
                        int seen = 0;
                        for (int i = 0; i < Lines.Count; i++)
                        {
                            if (Lines[i] == line) seen++;
                        }

                        if (seen >= times) return true;
                        long left = deadline - Environment.TickCount64;
                        if (left <= 0) return false;
                        System.Threading.Monitor.Wait(_lock, (int)left);
                    }
                }
            }

            public void WriteText(string text)
            {
                lock (_lock)
                {
                    Lines.Add(text);
                }
            }

            public void WriteLine(string line)
            {
                lock (_lock)
                {
                    Lines.Add(line);
                    System.Threading.Monitor.PulseAll(_lock);
                }
            }

            public void WriteError(string message)
            {
                lock (_lock)
                {
                    Errors.Add(message);
                }
            }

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
