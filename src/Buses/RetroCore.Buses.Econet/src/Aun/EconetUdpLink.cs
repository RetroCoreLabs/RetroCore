//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Econet.Aun
{
    /// <summary>
    /// The host-level glue that puts a single Econet station (a machine's
    /// <see cref="EconetController"/> seat) onto a real UDP Econet network: it owns a private
    /// <see cref="EconetBus"/>, a <see cref="UdpAunChannel"/>, and an <see cref="EconetAunGateway"/>
    /// wired together, plus the station ↔ host:port map. Drive <see cref="Poll"/> once per host
    /// frame so inbound datagrams are delivered on the emulation thread.
    /// </summary>
    /// <remarks>
    /// This is what makes Econet usable from the desktop: create a link per machine, map the
    /// peer stations to their <c>host:port</c>, and frames the machine's ADLC transmits to a
    /// remote station go out over UDP — and inbound ones are injected back into its ADLC. Use
    /// <see cref="EconetWireFormat.BeebEmRaw"/> to talk to a BeebEm peer running in native mode,
    /// or <see cref="EconetWireFormat.Aun"/> for AUN hosts.
    /// </remarks>
    public sealed class EconetUdpLink : IDisposable
    {
        private readonly EconetBus _bus;
        private readonly EconetController _station;
        private readonly UdpAunChannel _channel;
        private readonly EconetAunGateway _gateway;

        /// <summary>
        /// Join <paramref name="station"/> to a UDP Econet network.
        /// </summary>
        /// <param name="station">The machine's Econet seat (its <c>EconetStation</c>); its
        /// <c>StationNumber</c> must already be set.</param>
        /// <param name="listenPort">Local UDP port to bind (0 = OS-assigned; the AUN standard is 32768).</param>
        /// <param name="format">Wire format — AUN, or BeebEm raw native to talk to a BeebEm peer.</param>
        public EconetUdpLink(EconetController station, int listenPort = AunEndpoint.DefaultPort, EconetWireFormat format = EconetWireFormat.Aun)
        {
            _bus = new EconetBus();
            _station = station;
            _bus.AddDevice(station);
            _channel = new UdpAunChannel(listenPort);
            _gateway = new EconetAunGateway(_bus, _channel, station.StationNumber, format);
        }

        /// <summary>The Econet bus this link owns (for attaching extra in-process stations / a sniffer).</summary>
        public EconetBus Bus => _bus;

        /// <summary>The actual local UDP port bound (read back when constructed with port 0).</summary>
        public int LocalPort => _channel.LocalPort;

        /// <summary>Map a remote station number to the <c>host:port</c> it is reached at.</summary>
        /// <param name="station">The remote station number (1-254).</param>
        /// <param name="endpoint">The peer endpoint (e.g. a BeebEm host).</param>
        public void MapStation(int station, AunEndpoint endpoint) => _gateway.MapStation(station, endpoint);

        /// <summary>
        /// Sets the AUN subnet fallback so unmapped stations resolve as <c>&lt;subnet&gt;.&lt;station&gt;</c>
        /// (the RISC OS convention). The per-host map from <see cref="MapStation"/> still overrides it.
        /// </summary>
        /// <param name="subnetBase">The subnet base, e.g. <c>192.168.140.0</c>; null/blank clears it.</param>
        /// <param name="port">The UDP port for subnet-mapped stations (defaults to the AUN standard).</param>
        public void SetSubnet(string? subnetBase, int port) => _gateway.SetSubnet(subnetBase, port);

        /// <summary>
        /// Deliver any datagrams that have arrived since the last call, on the calling
        /// (emulation) thread. Call once per host frame so the bus/ADLC stay single-threaded.
        /// </summary>
        public void Poll()
        {
            _channel.Poll();
            // Advance the gateway's four-way-handshake timeout so a transaction whose remote peer
            // never answered falls back to Idle instead of hanging the machine on a retry.
            _gateway.ServiceTimeouts();
        }

        /// <summary>
        /// Close the socket, stop receiving, and take the station off this link's bus, so the
        /// station's machine stops listing a bus that no longer carries anything.
        /// </summary>
        public void Dispose()
        {
            _channel.Dispose();
            _bus.RemoveDevice(_station);
        }
    }
}
