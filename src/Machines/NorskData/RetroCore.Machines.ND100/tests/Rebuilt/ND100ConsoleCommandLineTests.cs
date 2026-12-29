//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Ctrl-E on the operator console's TCP line, in the host both programs use: what happens to the
    /// machine and the line besides the plain case, which <see cref="Nd100TcpConsoleBreakTests"/> has.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100ConsoleCommandLineTests
    {
        private const int LongestWait = 10_000;
        private const uint Loop = 64;
        private const ushort AddOneToA = 62721;     // AAA 1, 172401 octal
        private const ushort JumpBack = 43263;      // JMP *-1, 124377 octal

        private ND100InHost _host = null!;
        private Socket _caller = null!;
        private readonly StringBuilder _received = new StringBuilder();

        [SetUp]
        public void SetUp()
        {
            _received.Clear();
            _host = new ND100InHost();
            CPU.ND100.CpuND100 cpu = _host.Machine.Dbg_Cpu;
            cpu.Dbg_WritePhysicalWord(Loop, AddOneToA);
            cpu.Dbg_WritePhysicalWord(Loop + 1, JumpBack);
            int port = FreePort();
            _host.Command("console.serve " + port);
            _caller = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            _caller.Connect(IPAddress.Loopback, port);
            _host.Run(Loop);
            WaitUntilItRuns();
            Type("\u0005");
            WaitFor("runs it again.\r\n> ");
        }

        [TearDown]
        public void TearDown()
        {
            _caller.Dispose();
            _host.Dispose();
        }

        [Test]
        public void TheStoppedMachine_GetsNoMoreTime_UntilItIsRun()
        {
            Assert.That(SpinWait.SpinUntil(() => !_host.Engine.AutoRun, LongestWait), Is.True);
            Assert.That(_host.Machine.RunState, Is.EqualTo(Base.MachineRunState.Paused));
        }

        [Test]
        public void MachineRun_RunsItAgainToo_AndGivesTheLineBack()
        {
            Type("machine.run\r");

            WaitUntilItRuns();
            Assert.That(SpinWait.SpinUntil(() => !_host.Machine.ConnectionManager.ConsoleBreak!.InCommandMode, LongestWait), Is.True);
        }

        [Test]
        public void WhenTheCallerHangsUp_TheMachineStaysStopped_AndTheProgramCanRunIt()
        {
            _caller.Close();
            Assert.That(SpinWait.SpinUntil(() => !_host.Machine.ConnectionManager.ConsoleBreak!.InCommandMode, LongestWait), Is.True);
            Assert.That(_host.Machine.Dbg_Cpu.StopMode, Is.EqualTo(CPU.Base.StopMode.PAUSED));

            _host.Command("machine.run");

            WaitUntilItRuns();
        }

        [Test]
        public void MachineStop_OnTheLine_EndsTheCall()
        {
            Type("machine.stop\r");

            byte[] data = new byte[1024];
            _caller.ReceiveTimeout = LongestWait;
            while (_caller.Receive(data) > 0) { }
            Assert.That(_host.Current, Is.Null);
        }

        private void WaitUntilItRuns()
        {
            ushort before = _host.Machine.Dbg_Cpu.regs.currentRegisters.A;
            Assert.That(SpinWait.SpinUntil(() => _host.Machine.Dbg_Cpu.regs.currentRegisters.A != before, LongestWait), Is.True, "the machine runs");
        }

        private void Type(string text)
        {
            _caller.Send(Encoding.ASCII.GetBytes(text));
        }

        private void WaitFor(string text)
        {
            byte[] data = new byte[1024];
            Assert.That(SpinWait.SpinUntil(() =>
            {
                if (_caller.Available > 0) _received.Append(Encoding.Latin1.GetString(data, 0, _caller.Receive(data)));
                return _received.ToString().Contains(text, StringComparison.Ordinal);
            }, LongestWait), Is.True, "only got: " + _received);
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
