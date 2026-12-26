//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>
    /// Geometry / identity for the test drives. 128 sectors (64 KB), 4 × 4 × 8 CHS.
    /// </summary>
    internal sealed class TestAtaConfig : IAtaConfigurable
    {
        public uint TotalSectors => 128;
        public ushort Cylinders => 4;
        public ushort Heads => 4;
        public ushort SectorsPerTrack => 8;
        public bool Removable { get; }
        public string ModelNumber => "RETROCORE TEST ATA";
        public string SerialNumber => "SN0000001";
        public string FirmwareRevision => "1.0";

        public TestAtaConfig(bool removable = false) => Removable = removable;
    }

    /// <summary>
    /// A RAM-backed <see cref="AtaDevice"/> — the simplest concrete drive, used to
    /// exercise the bus + task-file behaviour without a StorageManager image.
    /// </summary>
    internal sealed class RamAtaDevice : AtaDevice
    {
        private readonly byte[] _storage;

        public RamAtaDevice(IAtaConfigurable config, int deviceId)
            : base(config, deviceId)
        {
            _storage = new byte[(int)config.TotalSectors * SectorSize];
        }

        /// <summary>The backing RAM, for test prefill / verification.</summary>
        public byte[] Storage => _storage;

        protected override void ReadBlock(uint lba, byte[] destination)
            => System.Array.Copy(_storage, (int)lba * SectorSize, destination, 0, SectorSize);

        protected override void WriteBlock(uint lba, byte[] source)
            => System.Array.Copy(source, 0, _storage, (int)lba * SectorSize, SectorSize);
    }
}
