//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Network
{
    /// <summary>
    /// An optional extra an Ethernet controller implements so the machine's Ethernet manager
    /// can read the card's own station (MAC) address as the guest has set it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The manager hands the address to a backend that passes only frames for the guest's
    /// cards (RetroIO's <c>IEthernetGuestAddresses</c>, the pcap backend). Without it that
    /// backend knows a card only after the card's first frame, so a host that still has the
    /// card's address in its ARP cache from an earlier run gets no answers until then
    /// (measured 2026-11-23 on the legacy ND-100 card: 0 of 4 pings).
    /// </para>
    /// <para>
    /// The address is read again on every poll, so a guest that loads a new one (the LANCE
    /// init block, the DP8390 PAR registers) is followed without any event.
    /// </para>
    /// </remarks>
    public interface IEthernetStationAddress
    {
        /// <summary>
        /// Copies the card's current station address.
        /// </summary>
        /// <param name="address">
        /// Receives the 6-byte address.
        /// </param>
        /// <returns>
        /// <c>true</c> when the card has an address; <c>false</c> when it has none yet (for
        /// example a LANCE the guest has not initialised).
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="address"/> is shorter than 6 bytes.
        /// </exception>
        bool TryGetStationAddress(Span<byte> address);
    }
}
