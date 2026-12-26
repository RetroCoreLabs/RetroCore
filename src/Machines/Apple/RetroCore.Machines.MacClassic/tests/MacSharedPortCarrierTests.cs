//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SCC.Z8530;

using NUnit.Framework;
namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The modem port set to shared on the Macintosh Plus: a client of the shared serial server is
    /// seen on CTS only. The other end's DTR reaches the Mac's CTS input, and DCD is not used by
    /// Macintosh computers (Inside Macintosh: Devices, Serial Driver, pages 7-4 to 7-7); on the Plus
    /// the SCC's DCD inputs are the mouse (Apple Technical Note DV16), so they must not move.
    /// </summary>
    [TestFixture]
    public sealed class MacSharedPortCarrierTests
    {
        /// <summary>CTS follows the client; DCD (the mouse) is never written.</summary>
        [Test]
        public void SharedModemPort_ClientDrivesCts_NotTheMouseDcd()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            Z8530SCC scc = machine.SCC;
            bool ctsBefore = scc.CTS_A;
            bool dcdBefore = scc.DCD_A;

            machine.ConfigureFromArgs(new[] { "--modem-port=shared" });
            Assert.That(scc.CTS_A, Is.False, "shared, no client");

            // A host registers the ports when it takes the machine; the test does the same.
            machine.InitializeActivity();
            FakeClient client = new FakeClient();
            Assert.That(machine.CharacterDevices.Attach("modem-port", client, "shared"), Is.True);
            Assert.That(scc.CTS_A, Is.True, "a client is on the line: its DTR reaches CTS (HSKi)");
            Assert.That(scc.DCD_A, Is.EqualTo(dcdBefore), "DCD is the mouse");

            machine.CharacterDevices.DetachTransport(client);
            Assert.That(scc.CTS_A, Is.False, "the client left");
            Assert.That(scc.DCD_A, Is.EqualTo(dcdBefore));

            machine.ConfigureFromArgs(new[] { "--modem-port=terminal" });
            Assert.That(scc.CTS_A, Is.EqualTo(ctsBefore));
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
