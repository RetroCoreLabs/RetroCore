//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Net;
using System.Net.Sockets;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>The ND-100's TCP ports: taken when a line is opened, free again when the machine is put away.</summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100HostConnectionTests
    {
        private ND100Machine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
        }

        [TearDown]
        public void TearDown()
        {
            _machine.ReleaseHostResources();
        }

        private static int FreePort()
        {
            using Socket probe = Open(0);
            return ((IPEndPoint)probe.LocalEndPoint!).Port;
        }

        private static Socket Open(int port)
        {
            Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Any, port));
                socket.Listen(1);
                return socket;
            }
            catch (SocketException)
            {
                socket.Dispose();
                throw;
            }
        }

        [Test]
        public void ThePutAwayMachine_LetsGoOfItsTerminalPort_AndHangsUpTheCaller()
        {
            int port = FreePort();
            Assert.That(_machine.ConnectionManager.StartTcpServer(port), Is.True);
            Assert.That(_machine.CreateAndRegisterDevice("TERM", 5, tcpPort: port), Is.Not.Null, _machine.LastAddError);
            using Socket caller = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            caller.ReceiveTimeout = 5000;
            caller.Connect(IPAddress.Loopback, port);
            _machine.ConnectionManager.PollNetwork();
            Assert.That(_machine.ConnectionManager.GetTcpServers()[0].ActiveConnections, Is.EqualTo(1));

            _machine.ReleaseHostResources();

            byte[] buffer = new byte[4096];
            int got;
            do
            {
                got = caller.Receive(buffer); // the greeting first, then the end of the line
            }
            while (got > 0);
            using Socket next = Open(port);
            Assert.That(_machine.ConnectionManager.GetTcpServers().Length, Is.EqualTo(0));
        }

        [TestCase("HDLC", (byte)1)]
        [TestCase("SYNCMODEM", (byte)0)]
        public void ThePutAwayMachine_LetsGoOfTheLineCardsPort(string card, byte number)
        {
            int port = FreePort();
            Assert.That(_machine.CreateAndRegisterDevice(card, number, listenPort: port), Is.Not.Null, _machine.LastAddError);
            using (Socket caller = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                caller.Connect(IPAddress.Loopback, port); // Windows tries again until the line's own thread listens
            }

            _machine.ReleaseHostResources();

            using Socket next = Open(port);
            Assert.That(_machine.ConnectionManager.StreamDeviceCount, Is.EqualTo(0));
        }

        [Test]
        public void APortThatAnotherProgramHas_IsNotReportedAsServed()
        {
            using Socket other = Open(0);
            int port = ((IPEndPoint)other.LocalEndPoint!).Port;

            Assert.That(_machine.ConnectionManager.StartTcpServer(port), Is.False);
            Assert.That(_machine.ConnectionManager.GetTcpServers().Length, Is.EqualTo(0));
        }

        [Test]
        public void ACardWhoseAddressIsTaken_IsRefusedWithTheReason_AndGetsNoLine()
        {
            int port = FreePort();
            Assert.That(_machine.ConnectionManager.StartTcpServer(port), Is.True);

            // Terminal 1 is the console, which every ND-100 has.
            Assert.That(_machine.CreateAndRegisterDevice("TERM", 1, tcpPort: port), Is.Null);

            Assert.That(_machine.LastAddError, Does.Contain("already used by"));
            Assert.That(_machine.ConnectionManager.GetTcpServers()[0].AssignedDeviceCount, Is.EqualTo(0));
        }
    }
}
