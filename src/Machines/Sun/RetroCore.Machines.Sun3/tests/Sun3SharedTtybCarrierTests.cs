//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Zilog.SCC.Z8530;

using NUnit.Framework;
namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// ttyb set to shared on the Sun-3: a client of the shared serial server is seen as a
    /// terminal on Sun's null-modem cable 530-1056, which crosses 4-5 and 6-20 and leaves pin 8
    /// (DCD) unconnected (Sun-3/60 Installation Manual 800-1987-05, Appendix B, Figure B-1). So CTS
    /// follows the client and DCD is left alone.
    /// </summary>
    [TestFixture]
    public sealed class Sun3SharedTtybCarrierTests
    {
        /// <summary>CTS goes up with the client and down when it leaves; DCD never moves.</summary>
        [Test]
        public void SharedTtyb_ClientDrivesCts_NotDcd()
        {
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            Z8530SCC scc = machine.SccConsole;
            bool ctsBefore = scc.CTS_B;
            bool dcdBefore = scc.DCD_B;

            machine.ConfigureFromArgs(new[] { "--ttyb=shared" });
            Assert.That(scc.CTS_B, Is.False, "shared, no client: no terminal on the cable");
            Assert.That(scc.DCD_B, Is.EqualTo(dcdBefore), "DCD is not on Sun's terminal cable");

            // A host registers the ports when it takes the machine; the test does the same.
            machine.InitializeActivity();
            FakeClient client = new FakeClient();
            Assert.That(machine.CharacterDevices.Attach("ttyb", client, "shared"), Is.True);
            Assert.That(scc.CTS_B, Is.True, "a client is on the line: the terminal's RTS reaches CTS");
            Assert.That(scc.DCD_B, Is.EqualTo(dcdBefore));

            machine.CharacterDevices.DetachTransport(client);
            Assert.That(scc.CTS_B, Is.False, "the client left");

            machine.ConfigureFromArgs(new[] { "--ttyb=terminal" });
            Assert.That(scc.CTS_B, Is.EqualTo(ctsBefore), "terminal again: CTS as before");
            Assert.That(scc.DCD_B, Is.EqualTo(dcdBefore));
        }
        /// <summary>
        /// A serial printer on ttyb is on the same cable 530-1056 (Sun-3/60 Installation Manual,
        /// page 15): it holds CTS, and DCD is left alone.
        /// </summary>
        [Test]
        public void PrinterOnTtyb_HoldsCts_NotDcd()
        {
            Sun3Machine machine = new Sun3Machine("60", new byte[0x10000]);
            Z8530SCC scc = machine.SccConsole;
            bool dcdBefore = scc.DCD_B;
            scc.CTS_B = false;

            machine.ConfigureFromArgs(new[] { "--ttyb=printer" });

            Assert.That(scc.CTS_B, Is.True, "the printer's RTS reaches CTS");
            Assert.That(scc.DCD_B, Is.EqualTo(dcdBefore), "DCD is not on the cable");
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
