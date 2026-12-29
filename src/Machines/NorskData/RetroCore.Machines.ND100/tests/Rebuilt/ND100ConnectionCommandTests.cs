//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using RetroCore.Buses.NDBus;
using RetroCore.Common;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The connection commands of the old ND-100 debugger: <c>connection.list</c>,
    /// <c>connection.servers</c>, <c>connection.drop</c> and <c>connection.trace</c>.
    /// A new ND-100 has one terminal line: the operator console, device number 1.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100ConnectionCommandTests
    {
        // Offset of "write output data" (IOX 305) in the terminal's register block.
        private const int WriteDataOffset = 5;

        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;
        private readonly List<string> _debuggerLines = new List<string>();
        private Logger.LogDestination _savedDestination;
        private Logger.LogMessage _handler = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
            _debuggerLines.Clear();
            _savedDestination = Logger.GetDebuggerDestination();
            Logger.SetDebuggerDestination(Logger.LogDestination.Event);
            Logger.SetDebuggerLevel(Logger.LogLevel.Information);
            _handler = (Logger.CoreLogMessage msg) => { lock (_debuggerLines) _debuggerLines.Add(msg.LogMessage ?? string.Empty); };
            Logger.OnLogDebugger += _handler;
        }

        [TearDown]
        public void TearDown()
        {
            Logger.OnLogDebugger -= _handler;
            Logger.SetDebuggerDestination(_savedDestination);
            TcpServerInfo[] servers = _machine.ConnectionManager.GetTcpServers();
            for (int i = 0; i < servers.Length; i++)
            {
                _machine.ConnectionManager.StopTcpServer(servers[i].Port);
            }
        }

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        // Prints one character on the console the way a program does: into the output
        // register, then the machine clock for one character time on the line.
        private void PrintOnConsole(char c)
        {
            NDBusTerminal console = _machine.mem.DefaultConsoleTerminal;
            console.Write(WriteDataOffset, c);
            int ticks = console.CharacterTicks + 10;
            for (int t = 0; t < ticks; t++)
                console.Clock();
        }

        // ── connection list ──────────────────────────────────────

        [Test]
        public void ConnectionList_OfANewMachine_ShowsTheConsole()
        {
            _run.RunText("connection.list");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                string.Empty,
                "ID    Device Name               Type         Status       Remote             Sent      Recv      Duration   Trace",
                new string('─', 108),
                "1     CONSOLE TERMINAL -  TE... Console      Active       -                  0         0         00:00:00   Off  ",
                new string('─', 108),
                "Total: 1 device(s)",
                string.Empty,
            }));
        }

        [Test]
        public void ConnList_IsTheSameCommand_AndCountsWhatWasSent()
        {
            PrintOnConsole('A');
            PrintOnConsole('B');
            PrintOnConsole('C');
            _run.RunText("connection.trace 1 on");
            _run.Clear();

            _run.RunText("connection.list");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[3], Is.EqualTo("1     CONSOLE TERMINAL -  TE... Console      Active       -                  3         0         00:00:00   On   "));
        }

        // ── connection.servers ───────────────────────────────────

        [Test]
        public void ConnectionServers_WithNoServer_SaysSo()
        {
            _run.RunText("connection.servers");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { string.Empty, "No TCP servers running", "Use 'connection.serve <port>' to start a server", string.Empty }));
        }

        [Test]
        public void ConnServers_ShowsAStartedServer()
        {
            int port = FreePort();
            _run.RunText("connection.serve " + port + " --name=Lines");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();

            _run.RunText("connection.servers");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[1], Is.EqualTo("Port     Name                   Connections    Max    Devices   "));
            Assert.That(_run.Lines[2], Is.EqualTo(new string('─', 62)));
            Assert.That(_run.Lines[3], Does.StartWith((port + "        ").Substring(0, 8) + " Lines                  0              "));
            Assert.That(_run.Lines[4], Is.EqualTo(new string('─', 62)));
        }

        // ── connection.drop ──────────────────────────────────────

        [Test]
        public void ConnectionDrop_TakesTheLineDown()
        {
            Assert.That(_machine.ConnectionManager.GetConnection(1).IsConnected, Is.True);

            _run.RunText("connection.drop 1");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Disconnected: CONSOLE TERMINAL -  TERMINAL 1 L:1 (1)" }));
            Assert.That(_machine.ConnectionManager.GetConnection(1).IsConnected, Is.False);

            _run.Clear();
            _run.RunText("connection.drop 1");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Device CONSOLE TERMINAL -  TERMINAL 1 L:1 (1) is not connected" }));
        }

        [Test]
        public void ConnectionDrop_WithoutANumber_WithAWordOrWithAnUnknownNumber_IsAnError()
        {
            _run.RunText("connection.drop");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Usage: connection.drop <deviceId>" }));
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Use 'connection.list' to see device IDs" }));

            _run.Clear();
            _run.RunText("connection.drop console");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Invalid device ID 'console'" }));

            _run.Clear();
            _run.RunText("connection.drop 77");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "No device with ID 77" }));
            Assert.That(_machine.ConnectionManager.GetConnection(1).IsConnected, Is.True);
        }

        // ── connection.trace ─────────────────────────────────────

        [Test]
        public void ConnectionTrace_OnAndOff_AndWithoutAWordItSwitchesOver()
        {
            _run.RunText("connection.trace 1 on");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Trace ON for CONSOLE TERMINAL -  TERMINAL 1 L:1 (1) (ID 1)" }));
            Assert.That(_machine.ConnectionManager.IsTraceEnabled(1), Is.True);

            _run.Clear();
            _run.RunText("connection.trace 1 OFF");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Trace OFF for CONSOLE TERMINAL -  TERMINAL 1 L:1 (1) (ID 1)" }));
            Assert.That(_machine.ConnectionManager.IsTraceEnabled(1), Is.False);

            _run.Clear();
            _run.RunText("connection.trace 1");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Trace ON for CONSOLE TERMINAL -  TERMINAL 1 L:1 (1) (ID 1)" }));
            Assert.That(_machine.ConnectionManager.IsTraceEnabled(1), Is.True);

            _run.Clear();
            _run.RunText("connection.trace 1");
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Trace OFF for CONSOLE TERMINAL -  TERMINAL 1 L:1 (1) (ID 1)" }));
            Assert.That(_machine.ConnectionManager.IsTraceEnabled(1), Is.False);
            Assert.That(_run.Errors, Is.Empty);
        }

        [Test]
        public void ConnectionTrace_WithAWrongWord_IsAnError_AndChangesNothing()
        {
            _run.RunText("connection.trace 1 maybe");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Expected 'on' or 'off', got 'maybe'" }));
            Assert.That(_machine.ConnectionManager.IsTraceEnabled(1), Is.False);

            _run.Clear();
            _run.RunText("connection.trace");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Usage: connection.trace <deviceId> [on|off]" }));

            _run.Clear();
            _run.RunText("connection.trace x");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Invalid device ID 'x'" }));

            _run.Clear();
            _run.RunText("connection.trace 77 on");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "No device with ID 77" }));
        }

        [Test]
        public void ConnectionTrace_ShowsEachCharacterTheConsolePrints_OnceEach_AndStopsWhenOff()
        {
            PrintOnConsole('X');
            _run.RunText("connection.trace 1 on");
            _run.RunText("connection.trace 1 off");
            _run.RunText("connection.trace 1 on");
            lock (_debuggerLines) _debuggerLines.Clear();

            PrintOnConsole('A');
            PrintOnConsole((char)0x0D);
            _run.RunText("connection.trace 1 off");
            PrintOnConsole('B');

            // The debugger output also carries the console's own characters ("A"); the trace
            // lines are the ones in square brackets.
            List<string> seen = new List<string>();
            lock (_debuggerLines)
            {
                for (int i = 0; i < _debuggerLines.Count; i++)
                    if (_debuggerLines[i].StartsWith('[')) seen.Add(_debuggerLines[i]);
            }

            Assert.That(seen, Is.EqualTo(new[] { "[CONSOLE TERM SEND] 41 | A", "[CONSOLE TERM SEND] 0D | ." }));
        }

        [Test]
        public void TheTraceLine_ShowsAtMost32Bytes_AndTellsHowManyMoreThereWere()
        {
            byte[] data = new byte[40];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(0x41 + (i % 26));

            string line = ND100CommandModule.FormatConnectionTrace("TERM", 5, TraceDirection.Receive, data, 40);

            Assert.That(line, Is.EqualTo("[TERM RECV] 41 42 43 44 45 46 47 48 49 4A 4B 4C 4D 4E 4F 50 51 52 53 54 55 56 57 58 59 5A 41 42 43 44 45 46 | ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEF... (+8)"));
        }

        [Test]
        public void TheTraceLine_OfADeviceWithNoName_ShowsItsNumber_AndOnlyTheBytesThatCount()
        {
            byte[] data = { 0x1B, 0x7F, 0x20, 0x7E, 0xFF };

            string line = ND100CommandModule.FormatConnectionTrace(null, 7, TraceDirection.Send, data, 4);

            Assert.That(line, Is.EqualTo("[ID:7 SEND] 1B 7F 20 7E | .. ~"));
        }
    }
}
