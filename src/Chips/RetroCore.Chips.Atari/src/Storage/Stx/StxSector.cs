//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Atari.Storage.Stx
{
    /// <summary>
    /// One sector of a Pasti (<c>.stx</c>) track: its address field as it stands on the disk, its data, and
    /// what the image knows about bits and times that are not ordinary.
    /// </summary>
    /// <remarks>
    /// The fields are those of the sector descriptor in J.-L. Guérin, "Pasti File Documentation" V0.5,
    /// section 2.2.2.
    /// </remarks>
    public sealed class StxSector
    {
        /// <summary>
        /// Flag bit 0: the width of the bits changes inside the sector (<see cref="TimingData"/>).
        /// </summary>
        public const byte FlagVariableTime = 0x01;

        /// <summary>
        /// Flag bit 3: checksum error, in the data, or in the address field when <see cref="FlagRnf"/> is set too.
        /// </summary>
        public const byte FlagCrc = 0x08;

        /// <summary>
        /// Flag bit 4: record not found, an address field without data.
        /// </summary>
        public const byte FlagRnf = 0x10;

        /// <summary>
        /// Flag bit 5: the data have the mark for deleted data.
        /// </summary>
        public const byte FlagDeleted = 0x20;

        /// <summary>
        /// Flag bit 7: some bits read differently each time (<see cref="FuzzyMask"/>).
        /// </summary>
        public const byte FlagFuzzy = 0x80;

        // The address field of an ordinary sector starts with three A1h sync bytes and the mark FEh, and its
        // checksum covers them (Guérin, "Floppy disk software"). CRC-CCITT over these four, start FFFFh.
        private const ushort CrcAfterIdMark = 0xB230;

        private readonly byte[]? _data;
        private readonly byte[]? _fuzzyMask;
        private byte[]? _timing;

        /// <summary>
        /// Makes a sector from the fields of a sector descriptor.
        /// </summary>
        /// <param name="dataOffset">
        /// Where the data start, in bytes from the start of the track data.
        /// </param>
        /// <param name="bitPosition">
        /// Place on the track in data bits from the index pulse.
        /// </param>
        /// <param name="readTime">
        /// Time to read the data in microseconds, 0 for the ordinary time.
        /// </param>
        /// <param name="idTrack">
        /// Track number in the address field.
        /// </param>
        /// <param name="idHead">
        /// Side number in the address field.
        /// </param>
        /// <param name="idSector">
        /// Sector number in the address field.
        /// </param>
        /// <param name="idSize">
        /// Size code in the address field.
        /// </param>
        /// <param name="idCrc">
        /// Checksum of the address field as it stands on the disk.
        /// </param>
        /// <param name="fdcStatus">
        /// The flags, see the Flag constants.
        /// </param>
        /// <param name="reserved">
        /// The last byte of the descriptor.
        /// </param>
        /// <param name="data">
        /// The data, <see cref="SectorSize"/> bytes, or null for a sector without data.
        /// </param>
        /// <param name="fuzzyMask">
        /// One byte for each data byte, a 1 bit for a stable bit; null when all are stable.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The data or the mask do not have the length of the sector.
        /// </exception>
        public StxSector(
            uint dataOffset,
            ushort bitPosition,
            ushort readTime,
            byte idTrack,
            byte idHead,
            byte idSector,
            byte idSize,
            ushort idCrc,
            byte fdcStatus,
            byte reserved,
            byte[]? data,
            byte[]? fuzzyMask)
        {
            DataOffset = dataOffset;
            BitPosition = bitPosition;
            ReadTime = readTime;
            IdTrack = idTrack;
            IdHead = idHead;
            IdSector = idSector;
            IdSize = idSize;
            IdCrc = idCrc;
            FdcStatus = fdcStatus;
            Reserved = reserved;

            if (data == null && !IsRecordNotFound)
                throw new ArgumentException("Only a sector with the record-not-found flag can be without data.", nameof(data));
            if (data != null && data.Length != SectorSize)
                throw new ArgumentException($"The size code says {SectorSize} bytes, the data have {data.Length}.", nameof(data));
            if (fuzzyMask != null && fuzzyMask.Length != SectorSize)
                throw new ArgumentException($"The size code says {SectorSize} bytes, the mask has {fuzzyMask.Length}.", nameof(fuzzyMask));

            _data = data;
            _fuzzyMask = fuzzyMask;
        }

        /// <summary>
        /// Makes an ordinary sector: right checksum, normal data mark, ordinary speed, no fuzzy bits.
        /// </summary>
        /// <param name="idTrack">
        /// Track number.
        /// </param>
        /// <param name="idHead">
        /// Side number.
        /// </param>
        /// <param name="idSector">
        /// Sector number.
        /// </param>
        /// <param name="idSize">
        /// Size code: 0 to 3 for 128, 256, 512 and 1024 bytes.
        /// </param>
        /// <param name="data">
        /// The data, as many bytes as the size code says.
        /// </param>
        /// <returns>
        /// The sector. Its place on the track is 0.
        /// </returns>
        public static StxSector CreateSimple(byte idTrack, byte idHead, byte idSector, byte idSize, byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            return CreateSimple(0, 0, idTrack, idHead, idSector, idSize, data);
        }

        // The same for a sector whose place is known.
        internal static StxSector CreateSimple(
            uint dataOffset, ushort bitPosition, byte idTrack, byte idHead, byte idSector, byte idSize, byte[] data)
        {
            ushort crc = AddToCrc(CrcAfterIdMark, idTrack);
            crc = AddToCrc(crc, idHead);
            crc = AddToCrc(crc, idSector);
            crc = AddToCrc(crc, idSize);
            return new StxSector(dataOffset, bitPosition, 0, idTrack, idHead, idSector, idSize, crc, 0, 0, data, null);
        }

        /// <summary>
        /// Where the data start, in bytes from the start of the track data.
        /// </summary>
        public uint DataOffset { get; }

        /// <summary>
        /// Place of the address field on the track, in data bits from the index pulse. A data bit takes 4
        /// microseconds, a whole turn about 50000 bits.
        /// </summary>
        public ushort BitPosition { get; }

        /// <summary>
        /// Time to read the data, in microseconds. 0 means the ordinary time, 32 microseconds a byte (16384 for
        /// 512 bytes); a difference below 2 percent is stored as 0 too.
        /// </summary>
        public ushort ReadTime { get; }

        /// <summary>
        /// Track number in the address field; it need not be the track the sector is on.
        /// </summary>
        public byte IdTrack { get; }

        /// <summary>
        /// Side number in the address field.
        /// </summary>
        public byte IdHead { get; }

        /// <summary>
        /// Sector number in the address field.
        /// </summary>
        public byte IdSector { get; }

        /// <summary>
        /// Size code in the address field, see <see cref="SectorSize"/>.
        /// </summary>
        public byte IdSize { get; }

        /// <summary>
        /// Checksum of the address field as it stands on the disk; it may be wrong on purpose.
        /// </summary>
        public ushort IdCrc { get; }

        /// <summary>
        /// The flags. Bits 5, 4 and 3 stand where the disk controller has them in its status register.
        /// </summary>
        public byte FdcStatus { get; }

        /// <summary>
        /// The last byte of the descriptor, usually 0.
        /// </summary>
        public byte Reserved { get; }

        /// <summary>
        /// Data bytes in the sector: 128, 256, 512 or 1024. Only the two low bits of the size code count, as in
        /// the disk controller (P. Putnik, "STX (Pasti) file format description").
        /// </summary>
        public int SectorSize => 128 << (IdSize & 0x03);

        /// <summary>
        /// The sector has an address field but no data.
        /// </summary>
        public bool IsRecordNotFound => (FdcStatus & FlagRnf) != 0;

        /// <summary>
        /// A checksum is wrong: of the address field when there are no data, else of the data.
        /// </summary>
        public bool HasCrcError => (FdcStatus & FlagCrc) != 0;

        /// <summary>
        /// Some bits of the data read differently each time. False for a sector without data.
        /// </summary>
        public bool HasFuzzyBits => (FdcStatus & (FlagFuzzy | FlagRnf)) == FlagFuzzy;

        /// <summary>
        /// The width of the bits changes inside the sector.
        /// </summary>
        public bool HasVariableTime => (FdcStatus & FlagVariableTime) != 0;

        /// <summary>
        /// The data, empty for a sector without data.
        /// </summary>
        public ReadOnlySpan<byte> Data => _data;

        /// <summary>
        /// One byte for each data byte: a 1 bit is stable, a 0 bit is random and new at every read (section
        /// 2.2.3). Empty when all bits are stable.
        /// </summary>
        public ReadOnlySpan<byte> FuzzyMask => _fuzzyMask;

        /// <summary>
        /// The time of each 16 data bytes, two bytes each with the high byte first, in units of 4 microseconds;
        /// 128 is the ordinary speed (section 2.2.5.2). Empty when the speed does not change.
        /// </summary>
        public ReadOnlySpan<byte> TimingData => _timing;

        /// <summary>
        /// Sets <see cref="TimingData"/>, which stands behind all sectors in the file.
        /// </summary>
        /// <param name="timing">
        /// Two bytes for each 16 data bytes.
        /// </param>
        internal void SetTimingData(byte[] timing) => _timing = timing;

        // CRC-CCITT, x^16 + x^12 + x^5 + 1, high bit first (FD179X data sheet, "CRC").
        private static ushort AddToCrc(ushort crc, byte value)
        {
            int sum = crc ^ (value << 8);
            for (int bit = 0; bit < 8; bit++)
            {
                sum = (sum & 0x8000) != 0 ? (sum << 1) ^ 0x1021 : sum << 1;
            }
            return (ushort)sum;
        }
    }
}
