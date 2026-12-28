//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old <c>device list</c>, <c>tcp status</c> and <c>show config</c> on an ND-100.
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
            _run.RunText("device.list");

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
            _run.RunText("device.add PT 0");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();

            _run.RunText("device.list");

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
                "Use 'connection.serve <port>' to start the server",
                string.Empty,
            }));
        }

        [Test]
        public void TcpStatus_ShowsEachStartedServer()
        {
            int first = FreePort();
            int second = FreePort();
            _run.RunText("connection.serve " + first + " --name=Lines");
            _run.RunText("connection.serve " + second + " --name=More");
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

        [Test]
        public void ShowConfig_OnANewMachine_HasTheOldParts()
        {
            _run.RunText("nd100.config.show --all");

            Assert.That(_run.Errors, Is.Empty);
            string[] keys = _machine.GetCpuConfigKeys();
            int n = keys.Length;
            Assert.That(n, Is.GreaterThan(3));
            Assert.That(_run.Lines.Count, Is.EqualTo(16 + n));
            Assert.That(_run.Lines[0], Is.Empty);
            Assert.That(_run.Lines[1], Is.EqualTo("ND100Machine Configuration"));
            Assert.That(_run.Lines[2], Is.EqualTo(new string('─', 80)));
            Assert.That(_run.Lines[3], Is.EqualTo("CPU: CpuND100"));
            for (int i = 0; i < n; i++)
            {
                Assert.That(_run.Lines[4 + i], Is.EqualTo("  " + keys[i] + ": " + _machine.GetCpuConfigValue(keys[i])));
            }

            Assert.That(_run.Lines[4 + n], Is.EqualTo("TCP: not running"));
            Assert.That(_run.Lines[5 + n], Is.Empty);
            Assert.That(_run.Lines[6 + n], Is.EqualTo("Devices:"));
            Assert.That(_run.Lines[7 + n], Is.EqualTo("  [ 0] RTC 1                        addr=00000000010  IRQ=13  ident=00000000001"));
            Assert.That(_run.Lines[8 + n], Is.EqualTo("  [ 1] CONSOLE TERMINAL -  TERMI... addr=00000000300  IRQ=10  ident=00000000001"));
            Assert.That(_run.Lines[9 + n], Is.Empty);
            Assert.That(_run.Lines[10 + n], Is.EqualTo("Mounted Media: (none)"));
            Assert.That(_run.Lines[11 + n], Is.Empty);
            Assert.That(_run.Lines[12 + n], Is.EqualTo("Controllers:"));
            Assert.That(_run.Lines[13 + n], Is.EqualTo("  term0           NDBusTerminal                  0 mounted"));
            Assert.That(_run.Lines[14 + n], Is.EqualTo(new string('─', 80)));
            Assert.That(_run.Lines[15 + n], Is.Empty);
        }

        [Test]
        public void ShowConfig_EndsWithAnEmptyLine()
        {
            _run.RunText("nd100.config.show --all");

            Assert.That(_run.Lines[_run.Lines.Count - 1], Is.Empty);
            Assert.That(_run.Lines[_run.Lines.Count - 2], Is.EqualTo(new string('─', 80)));
        }

        [TestCase(3000, false, "2 KB  R/W")]
        [TestCase(1023, true, "1023 B  R/O")]
        [TestCase(3 * 1024 * 1024 + 5, true, "3 MB  R/O")]
        public void ShowConfig_ListsAMountedFile_WithItsSizeAndWriteState(int size, bool readOnly, string tail)
        {
            string image = Path.Combine(Path.GetTempPath(), "nd100-showconfig-" + Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(image, new byte[size]);
            try
            {
                _run.RunText("device.controller.add SMD smd9");
                Assert.That(_run.Errors, Is.Empty);
                Assert.That(_machine.StorageManager.Mount("smd9", 2, image, readOnly), Is.True);
                _run.Clear();

                _run.RunText("nd100.config.show --all");

                int n = _machine.GetCpuConfigKeys().Length;
                Assert.That(_run.Errors, Is.Empty);
                Assert.That(_run.Lines.Count, Is.EqualTo(18 + n));
                Assert.That(_run.Lines[10 + n], Is.EqualTo("Mounted Media:"));
                Assert.That(_run.Lines[11 + n], Is.EqualTo("  smd9:2  " + Path.GetFileName(image) + "  " + tail));
                Assert.That(_run.Lines[12 + n], Is.Empty);
                Assert.That(_run.Lines[13 + n], Is.EqualTo("Controllers:"));
                Assert.That(_run.Lines[14 + n], Is.EqualTo("  term0           NDBusTerminal                  0 mounted"));
                Assert.That(_run.Lines[15 + n], Is.EqualTo("  smd9            NDBusDiscControllerSMD         1 mounted"));
                Assert.That(_run.Lines[16 + n], Is.EqualTo(new string('─', 80)));
            }
            finally
            {
                _machine.StorageManager.UnmountAll("smd9");
                File.Delete(image);
            }
        }

        [Test]
        public void ShowConfig_ShowsEachTcpServer_WithItsLines()
        {
            int port = FreePort();
            _run.RunText("connection.serve " + port + " --name=Lines");
            Assert.That(_run.Errors, Is.Empty);
            TcpServerInfo server = _machine.ConnectionManager.GetTcpServers()[0];
            _run.Clear();

            _run.RunText("nd100.config.show --all");

            int n = _machine.GetCpuConfigKeys().Length;
            Assert.That(_run.Lines[4 + n], Is.EqualTo("TCP: port " + port + " (Lines, 0 connections, " + server.AssignedDeviceCount + " devices)"));
            Assert.That(_run.Lines[5 + n], Is.Empty);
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
