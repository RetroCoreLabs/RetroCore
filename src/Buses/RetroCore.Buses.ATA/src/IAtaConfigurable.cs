//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// Geometry and identity metadata for an ATA drive — everything
    /// <see cref="AtaDevice"/> needs to build its IDENTIFY DEVICE response and to
    /// translate CHS addresses to LBA.
    /// </summary>
    /// <remarks>
    /// The 512-byte sector size is fixed (ATA hard disks and CompactFlash both use
    /// 512-byte logical sectors), so it is not part of this contract. A concrete
    /// drive computes its default geometry from <see cref="TotalSectors"/> when a
    /// host issues no INITIALIZE DEVICE PARAMETERS.
    /// </remarks>
    public interface IAtaConfigurable
    {
        /// <summary>Total addressable capacity in 512-byte LBA sectors.</summary>
        uint TotalSectors { get; }

        /// <summary>Default cylinder count reported by IDENTIFY (CHS geometry).</summary>
        ushort Cylinders { get; }

        /// <summary>Default head count reported by IDENTIFY (CHS geometry).</summary>
        ushort Heads { get; }

        /// <summary>Default sectors-per-track reported by IDENTIFY (CHS geometry).</summary>
        ushort SectorsPerTrack { get; }

        /// <summary><c>true</c> for removable media (CompactFlash) — sets the removable bit in IDENTIFY word 0.</summary>
        bool Removable { get; }

        /// <summary>Model string (IDENTIFY words 27-46, up to 40 characters).</summary>
        string ModelNumber { get; }

        /// <summary>Serial number string (IDENTIFY words 10-19, up to 20 characters).</summary>
        string SerialNumber { get; }

        /// <summary>Firmware revision string (IDENTIFY words 23-26, up to 8 characters).</summary>
        string FirmwareRevision { get; }
    }
}
