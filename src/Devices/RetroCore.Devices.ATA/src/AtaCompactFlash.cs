//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.ATA;

namespace RetroCore.Devices.ATA
{
    /// <summary>
    /// A CompactFlash card on an <see cref="AtaBus"/>. CompactFlash in
    /// <i>True-IDE mode</i> is electrically and logically an ATA drive, so this
    /// shares all of <see cref="AtaHardDisk"/>'s transfer and addressing logic; it
    /// exists as a distinct type for host wiring / registration clarity and to
    /// default a CompactFlash identity.
    /// </summary>
    /// <remarks>
    /// CompactFlash-specific IDENTIFY refinements (the CF signature word, 8-bit
    /// PIO mode) are a later enhancement — a True-IDE CF presents as a standard
    /// fixed ATA disk, which is what this models today.
    /// </remarks>
    public sealed class AtaCompactFlash : AtaHardDisk
    {
        /// <summary>
        /// Construct a CompactFlash drive.
        /// </summary>
        /// <param name="config">Geometry / identity for the card.</param>
        /// <param name="deviceId">Channel position: 0 (master) or 1 (slave).</param>
        /// <param name="unit">Storage unit index passed to the block callbacks (default 0).</param>
        public AtaCompactFlash(IAtaConfigurable config, int deviceId = 0, int unit = 0)
            : base(config, deviceId, unit)
        {
        }
    }
}
