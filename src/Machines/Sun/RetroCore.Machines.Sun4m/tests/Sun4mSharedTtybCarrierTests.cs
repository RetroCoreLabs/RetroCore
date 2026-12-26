//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SCC.Z8530;

using NUnit.Framework;
namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// ttyb set to shared on the Sun-4m: a client of the shared serial server is seen as a
    /// terminal on the null-modem cable of the SPARCstation 10 install manual, Appendix E, which
    /// joins pins 6 and 8 to the terminal's pin 20 and pin 5 to its pin 4. So CTS and DCD both
    /// follow the client. (Taken from the SPARCstation 10; not verified for the LX itself.)
    /// </summary>
    [TestFixture]
    public sealed class Sun4mSharedTtybCarrierTests
    {
        /// <summary>CTS and DCD go up with the client and down when it leaves.</summary>
        [Test]
        public void SharedTtyb_ClientDrivesCtsAndDcd()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine();
            Z8530SCC scc = machine.SccConsole;
            bool ctsBefore = scc.CTS_B;
            bool dcdBefore = scc.DCD_B;

            machine.ConfigureFromArgs(new[] { "--ttyb=shared" });
            Assert.That(scc.CTS_B, Is.False, "shared, no client");
            Assert.That(scc.DCD_B, Is.False, "shared, no client: no carrier");

            // A host registers the ports when it takes the machine; the test does the same.
            machine.InitializeActivity();
            FakeClient client = new FakeClient();
            Assert.That(machine.CharacterDevices.Attach("ttyb", client, "shared"), Is.True);
            Assert.That(scc.CTS_B, Is.True);
            Assert.That(scc.DCD_B, Is.True, "the terminal's DTR reaches DCD on this cable");

            machine.CharacterDevices.DetachTransport(client);
            Assert.That(scc.CTS_B, Is.False);
            Assert.That(scc.DCD_B, Is.False, "the client left: carrier drops");

            machine.ConfigureFromArgs(new[] { "--ttyb=terminal" });
            Assert.That(scc.CTS_B, Is.EqualTo(ctsBefore));
            Assert.That(scc.DCD_B, Is.EqualTo(dcdBefore));
        }
        /// <summary>A client of the shared serial server, as far as the port can tell.</summary>
        private sealed class FakeClient : IConsoleTransport
        {
            public string Name => "shared-client";
            public ConsoleTransportState State => ConsoleTransportState.Open;
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }
            public void Attach(IMachineConsole console) { }
            public void Detach() { }
        }    }
}
