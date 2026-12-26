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
    /// A concrete <see cref="IAtaConfigurable"/> — the geometry and identity for an
    /// ATA hard disk or CompactFlash card. Construct it explicitly, or derive the
    /// CHS geometry from a capacity with <see cref="FromSectors"/> /
    /// <see cref="FromBytes"/>.
    /// </summary>
    public sealed class AtaDiskConfig : IAtaConfigurable
    {
        /// <inheritdoc/>
        public uint TotalSectors { get; }

        /// <inheritdoc/>
        public ushort Cylinders { get; }

        /// <inheritdoc/>
        public ushort Heads { get; }

        /// <inheritdoc/>
        public ushort SectorsPerTrack { get; }

        /// <inheritdoc/>
        public bool Removable { get; }

        /// <inheritdoc/>
        public string ModelNumber { get; }

        /// <inheritdoc/>
        public string SerialNumber { get; }

        /// <inheritdoc/>
        public string FirmwareRevision { get; }

        /// <summary>
        /// Construct a configuration with explicit CHS geometry.
        /// </summary>
        /// <param name="totalSectors">Total addressable capacity in 512-byte sectors.</param>
        /// <param name="cylinders">Cylinder count (IDENTIFY CHS geometry).</param>
        /// <param name="heads">Head count (IDENTIFY CHS geometry).</param>
        /// <param name="sectorsPerTrack">Sectors per track (IDENTIFY CHS geometry).</param>
        /// <param name="model">Model string (up to 40 characters).</param>
        /// <param name="serial">Serial-number string (up to 20 characters).</param>
        /// <param name="firmware">Firmware revision (up to 8 characters).</param>
        /// <param name="removable"><c>true</c> for removable media (CompactFlash).</param>
        /// <exception cref="System.ArgumentOutOfRangeException">Thrown when <paramref name="totalSectors"/> is zero.</exception>
        public AtaDiskConfig(
            uint totalSectors,
            ushort cylinders,
            ushort heads,
            ushort sectorsPerTrack,
            string model = "RETROCORE ATA DISK",
            string serial = "00000000",
            string firmware = "1.0",
            bool removable = false)
        {
            if (totalSectors == 0)
                throw new System.ArgumentOutOfRangeException(nameof(totalSectors), "An ATA disk must have at least one sector.");

            TotalSectors = totalSectors;
            Cylinders = cylinders;
            Heads = heads;
            SectorsPerTrack = sectorsPerTrack;
            ModelNumber = model;
            SerialNumber = serial;
            FirmwareRevision = firmware;
            Removable = removable;
        }

        /// <summary>
        /// Build a configuration from a sector count, deriving a conventional
        /// 16-head / 63-sector CHS geometry (cylinders capped at the ATA limit of
        /// 16383). LBA addressing is unaffected by the reported geometry.
        /// </summary>
        /// <param name="totalSectors">Total capacity in 512-byte sectors.</param>
        /// <param name="model">Model string.</param>
        /// <param name="serial">Serial-number string.</param>
        /// <param name="firmware">Firmware revision.</param>
        /// <param name="removable"><c>true</c> for removable media.</param>
        /// <returns>A configuration with derived CHS geometry.</returns>
        public static AtaDiskConfig FromSectors(
            uint totalSectors,
            string model = "RETROCORE ATA DISK",
            string serial = "00000000",
            string firmware = "1.0",
            bool removable = false)
        {
            const int heads = 16;
            const int spt = 63;
            uint cylinders = totalSectors / (heads * spt);
            if (cylinders == 0) cylinders = 1;
            if (cylinders > 16383) cylinders = 16383;
            return new AtaDiskConfig(totalSectors, (ushort)cylinders, heads, spt, model, serial, firmware, removable);
        }

        /// <summary>
        /// Build a configuration from a byte capacity (rounded down to whole
        /// 512-byte sectors), deriving a conventional CHS geometry.
        /// </summary>
        /// <param name="bytes">Capacity in bytes.</param>
        /// <param name="model">Model string.</param>
        /// <param name="serial">Serial-number string.</param>
        /// <param name="firmware">Firmware revision.</param>
        /// <param name="removable"><c>true</c> for removable media.</param>
        /// <returns>A configuration with derived geometry.</returns>
        public static AtaDiskConfig FromBytes(
            long bytes,
            string model = "RETROCORE ATA DISK",
            string serial = "00000000",
            string firmware = "1.0",
            bool removable = false)
            => FromSectors((uint)(bytes / AtaDevice.SectorSize), model, serial, firmware, removable);
    }
}
