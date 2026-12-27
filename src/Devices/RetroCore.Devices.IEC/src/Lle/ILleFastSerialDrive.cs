//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.CIA.MOS6526;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// What a machine needs of a real-ROM drive to wire the fast serial (burst) lines to it:
    /// the drive's CIA, whose serial register carries the fast bytes, and the two switches that
    /// turn the wiring on. The 1571 (<see cref="Lle1571Drive"/>) and the 1581
    /// (<see cref="Lle1581Drive"/>) have it; the 1541 has no fast serial lines and does not.
    /// </summary>
    /// <remarks>
    /// One interface so a machine has one burst wiring for both drive families and no copy of
    /// it per drive model (the C128: <c>WireLleBurst</c> in C128Machine.cs).
    /// </remarks>
    public interface ILleFastSerialDrive
    {
        /// <summary>Gets the drive's number on the bus, for the bus trace.</summary>
        int DeviceNumber { get; }

        /// <summary>Gets the drive's CIA (6526 in the 1571, 8520 in the 1581).</summary>
        MOS6526 Cia { get; }

        /// <summary>
        /// Gets or sets a value indicating whether the CIA's SP and CNT pins are wired to the
        /// bus lines DATA and SRQ. Off until a machine turns it on.
        /// </summary>
        bool BurstWiringEnabled { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether received fast bytes arrive whole from the
        /// machine's CIA (<see cref="MOS6526.DeliverFastSerialByte"/>) in place of bit by bit
        /// over the bus lines. Needs <see cref="BurstWiringEnabled"/>.
        /// </summary>
        bool BurstReceiveWholeByte { get; set; }
    }
}
