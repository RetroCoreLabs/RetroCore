//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;
using NUnit.Framework;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The emulator-only extras: the host TCP/IP instruction (75) over the host's loopback
    /// network, and DIAGNOSE 8 host commands with the allowed-command list.
    /// </summary>
    [TestFixture]
    public class S370HostExtrasTests
    {
        /// <summary>Where the test program's input bytes are put.</summary>
        private const uint InputArea = 0x2000;

        /// <summary>Where the instruction copies a function's output.</summary>
        private const uint OutputArea = 0x3000;

        /// <summary>The CPU under test.</summary>
        private S370Cpu _cpu = null!;

        /// <summary>Main storage behind the bus.</summary>
        private byte[] _mem = null!;

        /// <summary>Shortcut to the registers.</summary>
        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            _mem = new byte[S370TestFixture.DefaultStorage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, S370TestFixture.DefaultStorage - 1, _mem, "main storage").Build();
            _cpu = new S370Cpu(bus, S370ModelProfile.Resolve(S370Model.System370)
                .With(S370Facility.HostTcpIp | S370Facility.HostCommandDiagnose), S370TestFixture.DefaultStorage, S370CpuIdentity.Generic);
        }

        [TearDown]
        public void TearDown() => _cpu.HostTcpIp?.Dispose();

        // ---------------------------------------------------------------- the settings

        [Test]
        public void Both_extras_are_off_by_default_and_their_codes_do_not_run()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370);
            Assert.That(cpu.Model.Has(S370Facility.HostTcpIp), Is.False);
            Assert.That(cpu.HostTcpIp, Is.Null);
            S370TestFixture.Load(mem, 0x100, 0x75, 0x00, 0x50, 0x00);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Operation));

            S370TestFixture.Load(mem, 0x100, 0x83, 0x24, 0x00, 0x08);
            cpu.Registers.PC = 0x100;
            cpu.ExecuteOne();
            Assert.That(cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification), "no code is built");
        }

        [Test]
        public void ConfigureOptionalFacilities_switches_groups_on_and_off()
        {
            (S370Cpu cpu, _) = S370TestFixture.Create(S370Model.System370);
            cpu.ConfigureOptionalFacilities(S370Facility.HostTcpIp | S370Facility.InstructionExtension);
            Assert.That(cpu.Instructionset.Lookup(0x75, 0).OpCodeName, Is.EqualTo("TCPIP"));
            Assert.That(cpu.Instructionset.Lookup(0x84, 0).OpCodeName, Is.EqualTo("BRXH"));
            Assert.That(cpu.HostTcpIp, Is.Not.Null);
            cpu.ConfigureOptionalFacilities(S370Facility.None);
            Assert.That(cpu.Instructionset.Lookup(0x84, 0).OpCodeName, Is.EqualTo("WRD"));
            Assert.That(cpu.Instructionset.Lookup(0x75, 0).Handler, Is.EqualTo((S370OpHandler)S370Handlers.OperationException));
            Assert.That(cpu.HostTcpIp, Is.Null);
            Assert.That(cpu.Model.Has(S370Facility.Translation), Is.True, "the model's own groups stay");
        }

        // ---------------------------------------------------------------- 75: host TCP/IP

        [Test]
        public void TCPIP_is_privileged_unless_the_problem_state_setting_is_on()
        {
            R.ProblemState = true;
            Exec();
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.PrivilegedOperation));

            _cpu.ConfigureOptionalFacilities(S370Facility.HostTcpIp | S370Facility.HostTcpIpProblemState);
            R.ProblemState = true;
            int rc = Call(1, 0, 0, Array.Empty<byte>(), out _);
            Assert.That(rc, Is.EqualTo(0), "INITAPI from the problem state");
        }

        [Test]
        public void TCPIP_conversation_registers_and_EBCDIC_to_ASCII()
        {
            byte[] hello = Ebcdic("Hello");
            int rc = Call(13, 0, 0, hello, out byte[] ascii);
            Assert.That(rc, Is.EqualTo(5));
            Assert.That(Encoding.ASCII.GetString(ascii), Is.EqualTo("Hello"));
            Assert.That(R.GetGeneral(14), Is.EqualTo(0u), "conversation ended");
            Assert.That(R.GetGeneral(15), Is.EqualTo(0u));
            rc = Call(14, 0, 0, Encoding.ASCII.GetBytes("Hi!"), out byte[] back);
            Assert.That(rc, Is.EqualTo(3));
            Assert.That(back, Is.EqualTo(new byte[] { 0xC8, 0x89, 0x5A }), "IBM 1047: H i !");
        }

        [Test]
        public void TCPIP_slot_that_holds_nothing_sets_R15_minus_1()
        {
            R.SetGeneral(0, 0);
            R.SetGeneral(3, 1);
            R.SetGeneral(14, 77);
            Exec();
            Assert.That(R.GetGeneral(15), Is.EqualTo(0xFFFFFFFFu));
        }

        [Test]
        public void TCPIP_client_connects_sends_and_receives_over_loopback()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            Socket? peer = null;
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                int s = Call(5, (2 << 16) | 1, 0, Array.Empty<byte>(), out _);
                Assert.That(s, Is.EqualTo(1), "first socket number");

                int rc = Until(() => Call(((uint)s << 16) | 7, 0x7F000001, (2 << 16) | port, Array.Empty<byte>(), out _));
                Assert.That(rc, Is.EqualTo(0), "connected");
                peer = listener.AcceptSocket();

                rc = Call(10, s, 0, Encoding.ASCII.GetBytes("HELLO"), out _);
                Assert.That(rc, Is.EqualTo(5));
                byte[] got = new byte[5];
                int n = 0;
                while (n < 5) n += peer.Receive(got, n, 5 - n, SocketFlags.None);
                Assert.That(Encoding.ASCII.GetString(got), Is.EqualTo("HELLO"));

                peer.Send(Encoding.ASCII.GetBytes("WORLD"));
                byte[] answer = Array.Empty<byte>();
                rc = Until(() => Call(11, s, 100, Array.Empty<byte>(), out answer));
                Assert.That(rc, Is.EqualTo(5));
                Assert.That(Encoding.ASCII.GetString(answer), Is.EqualTo("WORLD"));

                rc = Call(19, s, 0, Array.Empty<byte>(), out byte[] name);
                Assert.That(rc, Is.EqualTo(0));
                Assert.That(name, Is.EqualTo(new byte[] { 0, 2, (byte)(port >> 8), (byte)port, 127, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 }));

                Assert.That(Call(12, s, 0, Array.Empty<byte>(), out _), Is.EqualTo(0));
                Assert.That(_cpu.HostTcpIp!.OpenSockets, Is.EqualTo(0));
            }
            finally
            {
                peer?.Dispose();
                listener.Stop();
            }
        }

        [Test]
        public void TCPIP_server_binds_listens_accepts_and_a_nonblocking_receive_says_would_block()
        {
            int s = Call(5, (2 << 16) | 1, 0, Array.Empty<byte>(), out _);
            Assert.That(Call(((uint)s << 16) | 6, 0x7F000001, 2 << 16, Array.Empty<byte>(), out _), Is.EqualTo(0), "bind to port 0");
            Assert.That(Call(16, s, 0, Array.Empty<byte>(), out byte[] local), Is.EqualTo(0));
            int port = (local[2] << 8) | local[3];
            Assert.That(port, Is.Not.EqualTo(0));
            Assert.That(Call(8, s, 0, Array.Empty<byte>(), out _), Is.EqualTo(0), "listen");
            Assert.That(Call(9, s, 0, Array.Empty<byte>(), out _), Is.EqualTo(S370HostTcpIp.MustWait), "nothing waiting yet");

            using TcpClient client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            int c = Until(() => Call(9, s, 0, Array.Empty<byte>(), out _));
            Assert.That(c, Is.EqualTo(2), "accepted as socket 2");

            // Non-blocking (function 15, R8 = 1, R9 not 0): nothing to read is -1, error 35.
            Assert.That(Call(((uint)c << 16) | 15, 1, 1, Array.Empty<byte>(), out _), Is.EqualTo(0));
            Assert.That(Call(11, c, 10, Array.Empty<byte>(), out _), Is.EqualTo(-1));
            Assert.That(Call(2, c, 0, Array.Empty<byte>(), out _), Is.EqualTo(S370HostTcpIp.ErrorWouldBlock));

            Call(12, c, 0, Array.Empty<byte>(), out _);
            Call(12, s, 0, Array.Empty<byte>(), out _);
            Assert.That(_cpu.HostTcpIp!.OpenSockets, Is.EqualTo(0));
        }

        [Test]
        public void TCPIP_errors_for_a_socket_that_is_not_open()
        {
            Assert.That(Call(10, 9, 0, Encoding.ASCII.GetBytes("x"), out _), Is.EqualTo(-1));
            Assert.That(Call(2, 9, 0, Array.Empty<byte>(), out _), Is.EqualTo(S370HostTcpIp.ErrorNotSocket));
        }

        // ---------------------------------------------------------------- DIAGNOSE 8

        [Test]
        public void DIAGNOSE_8_refuses_a_command_not_on_the_list_and_does_not_run_it()
        {
            RecordingCommands host = new RecordingCommands("OUTPUT");
            _cpu.HostCommands = host;
            int cc = Diagnose("ECHO HI", 0x100, out string answer);
            Assert.That(host.Calls, Is.EqualTo(0));
            Assert.That(answer, Does.Contain("not allowed"));
            Assert.That(cc, Is.EqualTo(0));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0u), "R3 = 0 after the command");
        }

        [Test]
        public void DIAGNOSE_8_runs_an_allowed_command_and_returns_its_answer_in_EBCDIC()
        {
            RecordingCommands host = new RecordingCommands("HI THERE");
            _cpu.HostCommands = host;
            _cpu.AllowedHostCommands = new[] { "echo" };
            int cc = Diagnose("ECHO HI", 0x100, out string answer);
            Assert.That(host.Calls, Is.EqualTo(1));
            Assert.That(host.Last, Is.EqualTo("ECHO HI"));
            Assert.That(answer, Is.EqualTo("HI THERE"));
            Assert.That(cc, Is.EqualTo(0));
            Assert.That(R.GetGeneral(5), Is.EqualTo(8u), "R3+1 = the answer's length");
        }

        [Test]
        public void DIAGNOSE_8_answer_too_long_gives_cc1_and_the_rest_in_R3_plus_1()
        {
            _cpu.HostCommands = new RecordingCommands("HI THERE");
            _cpu.AllowedHostCommands = new[] { "ECHO" };
            int cc = Diagnose("ECHO HI", 3, out string answer);
            Assert.That(answer, Is.EqualTo("HI "));
            Assert.That(cc, Is.EqualTo(1));
            Assert.That(R.GetGeneral(5), Is.EqualTo(5u));
        }

        [Test]
        public void DIAGNOSE_8_checks_flags_and_registers_and_length_0_stops()
        {
            R.SetGeneral(4, 0x01000004);       // reserved flag bit
            Exec(0x83, 0x24, 0x00, 0x08);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));

            R.SetGeneral(3, 0x40000004);       // response wanted with R1=2, R3=3: next to each other
            Exec(0x83, 0x23, 0x00, 0x08);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));

            R.SetGeneral(4, 0);
            Exec(0x83, 0x24, 0x00, 0x08);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.STOP));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void DIAGNOSE_other_codes_are_a_specification_exception()
        {
            Exec(0x83, 0x24, 0x00, 0x0C);
            Assert.That(_cpu.LastProgramInterruption, Is.EqualTo(S370ProgramInterruption.Specification));
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Run DIAGNOSE 8 with a command at 0x2000 and a response buffer at 0x3000.</summary>
        /// <param name="command">The command line.</param>
        /// <param name="room">Response buffer length.</param>
        /// <param name="answer">The response stored, converted back.</param>
        /// <returns>The condition code.</returns>
        private int Diagnose(string command, uint room, out string answer)
        {
            byte[] e = Ebcdic(command);
            Array.Copy(e, 0, _mem, InputArea, e.Length);
            Array.Clear(_mem, (int)OutputArea, 256);
            R.SetGeneral(2, InputArea);
            R.SetGeneral(3, OutputArea);
            R.SetGeneral(4, 0x40000000u | (uint)e.Length);
            R.SetGeneral(5, room);
            Exec(0x83, 0x24, 0x00, 0x08);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            StringBuilder sb = new StringBuilder();
            for (uint k = 0; k < room && _mem[OutputArea + k] != 0; k++) sb.Append((char)S370HostTcpIp.EbcdicToAscii(_mem[OutputArea + k]));
            answer = sb.ToString();
            return R.ConditionCode;
        }

        /// <summary>One whole conversation of the TCP/IP instruction, as a program does it.</summary>
        /// <param name="func">R7.</param>
        /// <param name="aux1">R8.</param>
        /// <param name="aux2">R9.</param>
        /// <param name="input">The input bytes.</param>
        /// <param name="output">The output bytes copied back.</param>
        /// <returns>The function's return code (R4).</returns>
        private int Call(uint func, int aux1, int aux2, byte[] input, out byte[] output)
        {
            Array.Copy(input, 0, _mem, InputArea, input.Length);
            R.SetGeneral(0, 0);
            R.SetGeneral(1, (uint)input.Length);
            R.SetGeneral(3, 0);
            R.SetGeneral(5, InputArea);
            R.SetGeneral(7, func);
            R.SetGeneral(8, (uint)aux1);
            R.SetGeneral(9, (uint)aux2);
            Exec();
            Assert.That(R.GetGeneral(15), Is.EqualTo(0u), "first call");

            R.SetGeneral(0, 0);
            R.SetGeneral(3, 1);
            R.SetGeneral(5, OutputArea);
            Exec();
            Assert.That(R.GetGeneral(15), Is.EqualTo(0u), "second call");
            int length = (int)(R.GetGeneral(5) - OutputArea);
            output = new byte[length];
            Array.Copy(_mem, OutputArea, output, 0, length);
            return (int)R.GetGeneral(4);
        }

        /// <summary>Call until the return code is not -2 ("must wait"), for at most 5 seconds of host time.</summary>
        /// <param name="call">The call.</param>
        /// <returns>The first return code that is not -2.</returns>
        private static int Until(Func<int> call)
        {
            Stopwatch clock = Stopwatch.StartNew();
            int rc;
            do
            {
                rc = call();
            }
            while (rc == S370HostTcpIp.MustWait && clock.ElapsedMilliseconds < 5000);
            return rc;
        }

        /// <summary>Run TCPIP 0,0(0,5) at 0x100, again while it waits for host work (5 seconds at most).</summary>
        private void Exec() => Exec(0x75, 0x00, 0x50, 0x00);

        /// <summary>Run an instruction at 0x100 until it completes (at most 5 seconds of host time).</summary>
        /// <param name="bytes">The instruction.</param>
        private void Exec(params byte[] bytes)
        {
            S370TestFixture.Load(_mem, 0x100, bytes);
            R.PC = 0x100;
            Stopwatch clock = Stopwatch.StartNew();
            do
            {
                _cpu.ExecuteOne();
            }
            while (R.PC == 0x100 && _cpu.StopMode == StopMode.NONE && clock.ElapsedMilliseconds < 5000);
        }

        /// <summary>Text in IBM code page 1047.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The EBCDIC bytes.</returns>
        private static byte[] Ebcdic(string text)
        {
            byte[] b = new byte[text.Length];
            for (int k = 0; k < b.Length; k++) b[k] = S370HostTcpIp.AsciiToEbcdic((byte)text[k]);
            return b;
        }

        /// <summary>A host-command handler that records what it was asked.</summary>
        private sealed class RecordingCommands : IS370HostCommands
        {
            private readonly string _answer;

            /// <summary>Build it with a fixed answer.</summary>
            /// <param name="answer">The answer.</param>
            public RecordingCommands(string answer) => _answer = answer;

            /// <summary>Gets how many commands ran.</summary>
            public int Calls { get; private set; }

            /// <summary>Gets the last command line.</summary>
            public string Last { get; private set; } = string.Empty;

            /// <inheritdoc/>
            public string Run(string commandLine)
            {
                Calls++;
                Last = commandLine;
                return _answer;
            }
        }
    }
}
