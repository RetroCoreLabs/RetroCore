//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old <c>device list</c> and <c>tcp status</c> on an ND-100.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100DeviceListCommandTests
    {
        private static readonly string Line85 = new string('─', 85);

        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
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

        [Test]
        public void DeviceList_ListsTheCardsOfANewMachine()
        {
            _run.RunText("device list");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                string.Empty,
                "IO Devices:",
                Line85,
                "#    Name                           Address    IRQ   Ident        Type                ",
                Line85,
                "0    RTC 1                          00000000010 13    00000000001  NDBusRTC            ",
                "1    CONSOLE TERMINAL -  TERMINA... 00000000300 10    00000000001  NDBusTerminal       ",
                Line85,
                "Total: 2 device(s)",
                string.Empty,
            }));
        }

        [Test]
        public void DeviceList_ShowsACardThatWasAdded()
        {
            _run.RunText("device add PT 0");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();

            _run.RunText("nd100.device-list");

            Assert.That(_run.Lines.Count, Is.EqualTo(11));
            Assert.That(_run.Lines[7], Does.StartWith("2    "));
            Assert.That(_run.Lines[9], Is.EqualTo("Total: 3 device(s)"));
        }

        [Test]
        public void TcpStatus_WithNoServer_SaysSo()
        {
            _run.RunText("tcp status");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                string.Empty,
                "TCP Server: not running",
                "Use 'tcp start <port>' to start the server",
                string.Empty,
            }));
        }

        [Test]
        public void TcpStatus_ShowsEachStartedServer()
        {
            int first = FreePort();
            int second = FreePort();
            _run.RunText("tcp start " + first + " --name=Lines");
            _run.RunText("tcp start " + second + " --name=More");
            Assert.That(_run.Errors, Is.Empty);
            TcpServerInfo[] servers = _machine.ConnectionManager.GetTcpServers();
            Assert.That(servers.Length, Is.EqualTo(2));
            _run.Clear();

            _run.RunText("nd100.tcp-status");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines.Count, Is.EqualTo(6));
            Assert.That(_run.Lines[0], Is.Empty);
            Assert.That(_run.Lines[1], Is.EqualTo("Port     Name                 Connections    Max    Devices   "));
            Assert.That(_run.Lines[2], Is.EqualTo(new string('─', 60)));
            Assert.That(_run.Lines[3], Is.EqualTo(Row(servers[0])));
            Assert.That(_run.Lines[4], Is.EqualTo(Row(servers[1])));
            Assert.That(_run.Lines[3], Does.StartWith(first.ToString().PadRight(8) + " Lines                0              "));
            Assert.That(_run.Lines[4], Does.StartWith(second.ToString().PadRight(8) + " More                 0              "));
            Assert.That(_run.Lines[5], Is.Empty);
        }

        private static string Row(TcpServerInfo s)
        {
            return s.Port.ToString().PadRight(8) + " " + s.Name.PadRight(20) + " " + s.ActiveConnections.ToString().PadRight(14) + " "
                + s.MaxConnections.ToString().PadRight(6) + " " + s.AssignedDeviceCount.ToString().PadRight(10);
        }

        private static int FreePort()
        {
            TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }
    }
}
