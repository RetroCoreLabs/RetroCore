//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Hosting.Tests.Fakes;
using RetroCore.Machines.Base;
using RetroIO.Network.Ethernet;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A machine that is put away lets go of its network: until 2026-12-29 the port stayed open and
    /// the next machine could not have it ("Only one usage of each socket address").
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class EngineNetworkTests
    {
        [Test]
        public void DetachedMachine_HasItsNetworkClosed()
        {
            using EmulationEngine engine = new EmulationEngine();
            NetworkMachine machine = new NetworkMachine();
            OpenPort port = new OpenPort();
            machine.Ethernet.SetBackend(port, "listen:3094");
            machine.Ethernet.Start();
            engine.AttachMachine(machine);
            Assert.That(port.IsRunning, Is.True);

            engine.DetachMachine();

            Assert.That(port.IsRunning, Is.False);
            Assert.That(machine.Ethernet.Backend, Is.Null);
        }

        private sealed class OpenPort : IEthernetBackend
        {
            public event EthernetFrameHandler? OnFrameReceived
            {
                add { }
                remove { }
            }

            public bool IsRunning { get; private set; }

            public void Send(byte[] frame, int offset, int length) { }

            public void Poll() { }

            public void Start() => IsRunning = true;

            public void Stop() => IsRunning = false;
        }

        private sealed class NetworkMachine : MachineBase
        {
            public NetworkMachine() : this(new NullBus())
            {
            }

            private NetworkMachine(ISystemBus bus) : base(bus, new StubCpu(bus))
            {
            }

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0;
        }
    }
}
