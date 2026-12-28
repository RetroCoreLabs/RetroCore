//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// The console commands of the debugger (<c>consoleEnable</c>, <c>consoleRead</c>,
    /// <c>consoleWrite</c>) against a machine's console port.
    /// </summary>
    [TestFixture]
    public class ConsoleHandlerTests
    {
        private MockMachineWithConsole _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachineWithConsole.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        private DapResponse Write(string input, bool hex = false)
        {
            return _client.SendRequest(DapCommands.ConsoleWrite, new ConsoleWriteRequest { Terminal = 192, Input = input, Hex = hex });
        }

        // ── consoleWrite ─────────────────────────────────────────────

        [Test]
        public void Write_PlainText_IsTypedByteForByte()
        {
            DapResponse r = Write("SYSTEM");

            Assert.That(r.Success, Is.True);
            Assert.That(DapClient.DeserializeBody<ConsoleWriteResponseBody>(r).Sent, Is.EqualTo(6));
            Assert.That(_machine.Port.Typed, Is.EqualTo(new byte[] { (byte)'S', (byte)'Y', (byte)'S', (byte)'T', (byte)'E', (byte)'M' }));
        }

        [Test]
        public void Write_BackslashForms_BecomeControlCharacters()
        {
            // \u001B Escape, \r Enter, \n LF, \t Tab, \\ one backslash.
            DapResponse r = Write("\\u001BA\\rB\\nC\\tD\\\\E");

            Assert.That(r.Success, Is.True);
            Assert.That(_machine.Port.Typed, Is.EqualTo(new byte[]
            {
                0x1B, (byte)'A', 0x0D, (byte)'B', 0x0A, (byte)'C', 0x09, (byte)'D', (byte)'\\', (byte)'E',
            }));
        }

        [Test]
        public void Write_BackslashBeforeAnotherLetter_IsTypedAsItStands()
        {
            Write("\\q");

            Assert.That(_machine.Port.Typed, Is.EqualTo(new byte[] { (byte)'\\', (byte)'q' }));
        }

        [Test]
        public void Write_HexPrefix_TypesTheBytes_NotTheText()
        {
            DapResponse r = Write("hex:1B0D");

            Assert.That(r.Success, Is.True);
            Assert.That(DapClient.DeserializeBody<ConsoleWriteResponseBody>(r).Sent, Is.EqualTo(2));
            Assert.That(_machine.Port.Typed, Is.EqualTo(new byte[] { 0x1B, 0x0D }));
        }

        [Test]
        public void Write_HexFlag_TypesTheBytes()
        {
            DapResponse r = Write("0d0a", hex: true);

            Assert.That(r.Success, Is.True);
            Assert.That(_machine.Port.Typed, Is.EqualTo(new byte[] { 0x0D, 0x0A }));
        }

        [Test]
        public void Write_WhenTheConsoleIsFull_FailsAndSaysHowManyWereTaken()
        {
            _machine.Port.Capacity = 3;

            DapResponse r = Write("HELLO");

            Assert.That(r.Success, Is.False);
            Assert.That(r.Message, Does.Contain("3 of 5"));
            Assert.That(_machine.Port.Typed.Count, Is.EqualTo(3));
        }

        // ── the old spellings: $console/enable, $console/read, $console/write ──

        [Test]
        public void TheOldSpellings_DoTheSameAsTheNewOnes_AndAnswerUnderTheNameSent()
        {
            DapResponse enable = _client.SendRequest("$console/enable", new ConsoleEnableRequest { Terminal = 192, Enable = true });
            Assert.That(enable.Success, Is.True, enable.Message);
            Assert.That(enable.Command, Is.EqualTo("$console/enable"));

            _machine.Port.Print("ENTER ");
            DapResponse read = _client.SendRequest<object>("$console/read", null);
            Assert.That(read.Success, Is.True, read.Message);
            Assert.That(read.Command, Is.EqualTo("$console/read"));
            Assert.That(DapClient.DeserializeBody<ConsoleReadResponseBody>(read).Output, Is.EqualTo("ENTER "));

            DapResponse write = _client.SendRequest("$console/write", new ConsoleWriteRequest { Terminal = 192, Input = "AB" });
            Assert.That(write.Success, Is.True, write.Message);
            Assert.That(write.Command, Is.EqualTo("$console/write"));
            Assert.That(_machine.Port.Typed, Is.EqualTo(new byte[] { (byte)'A', (byte)'B' }));
        }

        // ── consoleEnable / consoleRead ──────────────────────────────

        [Test]
        public void Read_AfterEnable_ReturnsWhatWasPrinted_Once()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            _machine.Port.Print("ENTER ");

            Assert.That(_client.ConsoleRead().Output, Is.EqualTo("ENTER "));
            Assert.That(_client.ConsoleRead().Output, Is.EqualTo(""), "A read empties the store.");
        }

        [Test]
        public void Read_WithoutEnable_IsEmpty()
        {
            _machine.Port.Print("lost");

            Assert.That(_client.ConsoleRead().Output, Is.EqualTo(""));
            Assert.That(_machine.Port.OutputListeners, Is.EqualTo(0));
        }

        [Test]
        public void Enable_Twice_DoesNotDoubleTheCharacters()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            _client.ConsoleEnable(terminal: 192, enable: true);
            _machine.Port.Print("AB");

            Assert.That(_machine.Port.OutputListeners, Is.EqualTo(1));
            Assert.That(_client.ConsoleRead().Output, Is.EqualTo("AB"));
        }

        [Test]
        public void Enable_Again_ThrowsAwayWhatWasKept()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            _machine.Port.Print("old");
            _client.ConsoleEnable(terminal: 192, enable: true);
            _machine.Port.Print("new");

            Assert.That(_client.ConsoleRead().Output, Is.EqualTo("new"));
        }

        [Test]
        public void Disable_StopsKeeping()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            _machine.Port.Print("A");
            _client.ConsoleEnable(terminal: 192, enable: false);
            _machine.Port.Print("B");

            Assert.That(_machine.Port.OutputListeners, Is.EqualTo(0));
            Assert.That(_client.ConsoleRead().Output, Is.EqualTo("A"));
        }

        [Test]
        public void Read_KeepsOnlyTheNewest8192Bytes()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            _machine.Port.Print(new string('x', 9000));
            _machine.Port.Print("END");

            string output = _client.ConsoleRead().Output;
            Assert.That(output.Length, Is.EqualTo(8191), "A ring of 8192 holds one less.");
            Assert.That(output, Does.EndWith("xEND"));
        }

        [Test]
        public void Detach_LetsGoOfTheConsole()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            Assert.That(_machine.Port.OutputListeners, Is.EqualTo(1));

            _session.Detach();

            Assert.That(_machine.Port.OutputListeners, Is.EqualTo(0));
        }
    }

    /// <summary>The console commands against a machine that has no console port.</summary>
    [TestFixture]
    public class ConsoleHandlerWithoutConsoleTests
    {
        [Test]
        public void EnableAndWrite_Fail_AndSaySo()
        {
            MockMachine machine = MockMachine.Create();
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();

            DapResponse enable = client.SendRequest(DapCommands.ConsoleEnable, new ConsoleEnableRequest { Terminal = 192, Enable = true });
            DapResponse write = client.SendRequest(DapCommands.ConsoleWrite, new ConsoleWriteRequest { Terminal = 192, Input = "x" });

            Assert.That(enable.Success, Is.False);
            Assert.That(enable.Message, Does.Contain("no console port"));
            Assert.That(write.Success, Is.False);
            Assert.That(write.Message, Does.Contain("not supported on this machine"));
            Assert.That(client.ConsoleRead().Output, Is.EqualTo(""));
        }
    }
}
