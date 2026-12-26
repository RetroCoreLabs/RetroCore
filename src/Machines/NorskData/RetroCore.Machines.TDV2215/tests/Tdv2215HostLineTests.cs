//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Transports.Tcp;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// What the machine itself still decides about its host line: whether to honour the terminal's
    /// DTR, and the API that puts a serial port or a TCP client on SIO channel A.
    /// </summary>
    /// <remarks>
    /// The <c>com</c>, <c>baud</c>, <c>format</c>, <c>host</c> and <c>port</c> options this fixture
    /// used to cover are gone: what a port is connected to is not a property of the machine, and
    /// every machine with a serial port would have had to grow the same five. The Serial Ports
    /// window and the <c>Ports</c> section of the machine's config file do it for all of them now,
    /// through the same <c>console.attach</c> grammar.
    /// No test opens a serial port that exists: COM99 is a well-formed name no test host has, so the
    /// transport must land in the Failed state and the machine must keep running without a line.
    /// </remarks>
    [TestFixture]
    public class Tdv2215HostLineTests
    {
        private const string MissingPort = "COM99";

        private static bool SpinUntil(Func<bool> condition, int timeoutMs)
        {
            int waited = 0;
            while (waited < timeoutMs)
            {
                if (condition()) return true;
                Thread.Sleep(10);
                waited += 10;
            }
            return condition();
        }

        /// <summary>
        /// The port honours the terminal's DTR while a host is on the line, and stops honouring it
        /// when the host goes away. It is not a preference and there is no option for it: a
        /// terminal with a host on the line uses the pin to say whether it can take more, and an
        /// idle one drives it for its own reasons and must still be given what is written to it.
        /// </summary>
        [Test]
        public void TheDtrGate_FollowsTheCable()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            Adapters.Console.Zilog.Z80Sio2ChannelConsole port =
                (Adapters.Console.Zilog.Z80Sio2ChannelConsole)((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(port);
            machine.Reset();
            machine.Run(1_000_000);
            Assert.That(port.HoldInputWhileDtrReleased, Is.False, "no host, so the pin is not read");

            OpenHost host = new OpenHost();
            machine.CharacterDevices.Attach(port.Name, host, "fake");
            machine.Run(9_000_000);
            Assert.That(port.HoldInputWhileDtrReleased, Is.True, "a host is on the line, so DTR is honoured");

            host.State = ConsoleTransportState.Closed;
            machine.Run(2_000_000);
            Assert.That(port.HoldInputWhileDtrReleased, Is.False, "the host went away, so the pin stops gating");
        }

        /// <summary>
        /// A host that is simply open, so the machine's cable model raises carrier.
        /// </summary>
        private sealed class OpenHost : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;
            public string Name => "fake";
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }
            public void Attach(IMachineConsole console) { }
            public void Detach() { State = ConsoleTransportState.Closed; }
        }

        [Test]
        public void ConfigureHostLine_ClearsTheSerialPort()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ConfigureSerialHostLine(MissingPort, 115200);
            Assert.That(machine.HostLine, Is.InstanceOf<SerialPortTransport>());

            machine.ConfigureHostLine("localhost", 9000);
            Assert.That(machine.HostLine, Is.InstanceOf<TcpConnectTransport>());

            machine.ConfigureHostLine(string.Empty, 9000);
            Assert.That(machine.HostLine, Is.Null);
        }
    }
}
