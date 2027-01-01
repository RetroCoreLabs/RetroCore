//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Writes the contents the battery memory (MK48T08) of a Sun-4m has when OpenBIOS is its firmware: the
    /// settings of the firmware in the NVRAM format of the Common Hardware Reference Platform (CHRP), and the
    /// IDPROM of the machine behind them.
    /// </summary>
    /// <remarks>
    /// Source of the format: Linux on Power Architecture Reference (LoPAR), chapter "Non-Volatile Memory", which
    /// carries the NVRAM format of CHRP on. The rules used here, by the headings of that chapter:
    ///  - "Structure": the memory is a row of partitions with no space between them. Each starts with a header of 16 bytes.
    ///  - "Structure", field "length": the whole partition, header and data, in blocks of 16 bytes.
    ///  - "Signatures": 70h is the partition with the settings, 7Fh is free space.
    ///  - "System (0x70)": the settings partition is named "common". It holds strings of the form name=value.
    ///  - "Free Space (0x7F)": all space not used is in a partition of this kind, and its name is 12 bytes of 77h.
    /// The number in the length field has its high byte first, the byte order of the PowerPC and the SPARC.
    ///
    /// The names of the settings are those of Open Firmware (IEEE Std 1275), which OpenBIOS is an implementation of
    /// (README of OpenBIOS). Sun's OpenBoot 3.x Command Reference Manual, table 3-1, describes them. A setting that
    /// is not in the memory has its default value (LoPAR, "OF Configuration Variables").
    /// </remarks>
    public static class Sun4mNvramLayout
    {
        // The IDPROM, behind the partitions and in front of the eight registers of the clock (1FF8h).
        private const int IdpromOffset = 0x1FD8;

        // A partition is a whole number of 16-byte blocks. The last whole block in front of the IDPROM ends here.
        private const int PartitionsEnd = IdpromOffset & ~(BlockSize - 1);

        private const int BlockSize = 16;

        // Header, LoPAR table "NVRAM Structure": signature, checksum, length (2 bytes), name (12 bytes).
        private const int ChecksumField = 1;
        private const int LengthField = 2;
        private const int NameField = 4;
        private const int HeaderSize = 16;

        private const byte SystemSignature = 0x70;
        private const byte FreeSpaceSignature = 0x7F;

        // Size of the settings partition. No document gives one for this machine; half of the memory leaves room
        // for a long start-up script (nvramrc).
        private const int SystemPartitionSize = 0x1000;

        // A setting's name has 1 to 31 characters (LoPAR, "Name").
        private const int LongestName = 31;

        // The address when the caller gives none: Sun's three bytes and three chosen here. A machine keeps it, and
        // its host ID, from one start to the next.
        private static ReadOnlySpan<byte> DefaultMac => [0x08, 0x00, 0x20, 0x12, 0x34, 0x56];

        // Bytes of the IDPROM.
        private const int IdpromMac = 2;
        private const int MacLength = 6;
        private const int IdpromChecksum = 15;

        /// <summary>
        /// Writes the partitions and the IDPROM. The clock registers from 1FF8h on are not touched.
        /// </summary>
        /// <param name="nvram">
        /// The bytes of the battery memory, 8 KB.
        /// </param>
        /// <param name="machineId">
        /// The machine type, byte 1 of the IDPROM.
        /// </param>
        /// <param name="macAddress">
        /// The six bytes of the Ethernet address, or <see langword="null"/> for 08:00:20:12:34:56. Its last
        /// three bytes are the serial number too.
        /// </param>
        /// <param name="envVars">
        /// Settings of the firmware, each <c>name=value</c>, or <see langword="null"/> for none.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The memory is too small, the address is not six bytes, or a setting is not in the form the format
        /// allows or does not fit.
        /// </exception>
        public static void Seed(byte[] nvram, byte machineId, byte[]? macAddress = null, IList<string>? envVars = null)
        {
            ArgumentNullException.ThrowIfNull(nvram);
            if (nvram.Length < IdpromOffset + SunIdpromBlob.Length)
            {
                throw new ArgumentException("The battery memory is too small for the partitions and the IDPROM.", nameof(nvram));
            }

            if (macAddress != null && macAddress.Length != MacLength)
            {
                throw new ArgumentException("An Ethernet address has six bytes.", nameof(macAddress));
            }

            Span<byte> partitions = nvram.AsSpan(0, PartitionsEnd);
            partitions.Clear();

            Span<byte> system = partitions.Slice(0, SystemPartitionSize);
            "common"u8.CopyTo(system.Slice(NameField));
            FinishHeader(system, SystemSignature);
            WriteSettings(system.Slice(HeaderSize), envVars);

            Span<byte> free = partitions.Slice(SystemPartitionSize);
            free.Slice(NameField, HeaderSize - NameField).Fill(0x77);
            FinishHeader(free, FreeSpaceSignature);

            WriteIdprom(nvram.AsSpan(IdpromOffset, SunIdpromBlob.Length), machineId, macAddress == null ? DefaultMac : macAddress);
        }

        // Fills in the signature and the length of a partition whose name is in place, and then the checksum.
        private static void FinishHeader(Span<byte> partition, byte signature)
        {
            int blocks = partition.Length / BlockSize;
            partition[0] = signature;
            partition[LengthField] = (byte)(blocks >> 8);
            partition[LengthField + 1] = (byte)blocks;
            partition[ChecksumField] = HeaderChecksum(partition.Slice(0, HeaderSize));
        }

        // The checksum "covers the signature, length, and name fields" and is made byte by byte: "add, and add 1 back
        // to the sum if a carry resulted" (LoPAR, "NVRAM Structure"). Carries can be added back at the end: each is
        // worth 256 in the sum, and 256 and 1 are the same number when 255 counts as 0. A sum that is not 0 never
        // becomes 0 on the way, which is why a good header never has a checksum of 0.
        private static byte HeaderChecksum(ReadOnlySpan<byte> header)
        {
            int sum = header[0];
            for (int i = LengthField; i < HeaderSize; i++)
            {
                sum += header[i];
            }

            while (sum > 0xFF)
            {
                sum = (sum >> 8) + (sum & 0xFF);
            }

            return (byte)sum;
        }

        // The strings one after the other, each ended by a 0. Behind the last one comes one more 0, the end of the
        // list (LoPAR, "System (0x70)": "terminated with at least two NULL characters"). The area is all 0 before.
        private static void WriteSettings(Span<byte> data, IList<string>? settings)
        {
            if (settings == null)
            {
                return;
            }

            int position = 0;
            for (int i = 0; i < settings.Count; i++)
            {
                string setting = settings[i];
                CheckSetting(setting);
                if (position + setting.Length + 2 > data.Length)
                {
                    throw new ArgumentException("The settings do not fit in the battery memory.", nameof(settings));
                }

                for (int j = 0; j < setting.Length; j++)
                {
                    data[position++] = (byte)setting[j];
                }

                position++;
            }
        }

        // LoPAR, "Name": 1 to 31 printable characters, no capitals and none of / \ : [ ] @. "Value": bytes 01h to FEh stand
        // for themselves; FFh starts a code for bytes that cannot, which no setting of this machine needs.
        private static void CheckSetting(string setting)
        {
            int nameLength = setting.IndexOf('=');
            bool good = nameLength >= 1 && nameLength <= LongestName;
            for (int i = 0; i < setting.Length && good; i++)
            {
                char c = setting[i];
                good = i < nameLength
                    ? c > ' ' && c < 0x7F && !char.IsAsciiLetterUpper(c) && !@"/\:[]@".Contains(c)
                    : c >= 0x01 && c <= 0xFE;
            }

            if (!good)
            {
                throw new ArgumentException($"\"{setting}\" is not a setting of the form name=value.", nameof(setting));
            }
        }

        private static void WriteIdprom(Span<byte> target, byte machineId, ReadOnlySpan<byte> macAddress)
        {
            SunIdpromBlob.Format(machineId, macAddress.Slice(MacLength / 2).ToArray()).CopyTo(target);

            // Format writes Sun's own three bytes at the front of the address. The caller's may be others, so the
            // checksum, the exclusive OR of the 15 bytes before it, is made again.
            macAddress.CopyTo(target.Slice(IdpromMac));
            byte checksum = 0;
            for (int i = 0; i < IdpromChecksum; i++)
            {
                checksum ^= target[i];
            }

            target[IdpromChecksum] = checksum;
        }
    }
}
