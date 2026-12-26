//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Contract tests for <see cref="NullTransport"/>.
    /// </summary>
    [TestFixture]
    public sealed class NullTransportTests
    {
        [Test]
        public void Attach_TransitionsIdleToOpen_AndDetachReturnsToClosed()
        {
            NullTransport transport = new NullTransport();
            FakeMachineConsole console = new FakeMachineConsole();
            Assert.That(transport.State, Is.EqualTo(ConsoleTransportState.Idle));

            transport.Attach(console);
            Assert.That(transport.State, Is.EqualTo(ConsoleTransportState.Open));

            transport.Detach();
            Assert.That(transport.State, Is.EqualTo(ConsoleTransportState.Closed));
        }

        [Test]
        public void Attach_IsIdempotent_WhenCalledWithSamePort()
        {
            NullTransport transport = new NullTransport();
            FakeMachineConsole console = new FakeMachineConsole();
            int stateChanges = 0;
            transport.OnStateChanged += (s, r) => stateChanges++;

            transport.Attach(console);
            int after = stateChanges;
            transport.Attach(console);
            Assert.That(stateChanges, Is.EqualTo(after), "Re-attaching the same port must not raise additional state-change events.");
        }

        [Test]
        public void OutputBytes_AreSilentlyDiscarded_AndNeverDeliveredAsInput()
        {
            NullTransport transport = new NullTransport();
            FakeMachineConsole console = new FakeMachineConsole();
            transport.Attach(console);

            console.EmitFromMachine((byte)'H');
            console.EmitFromMachine((byte)'i');

            Assert.That(console.HostWriteLog.Count, Is.EqualTo(0), "NullTransport must never feed input back into the port.");
        }
    }
}
