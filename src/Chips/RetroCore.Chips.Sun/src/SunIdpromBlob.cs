//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Sun IDPROM blob format — the 32-byte read-only identity block
    /// every Sun machine (Sun-2 / Sun-3 / Sun-4 / SPARCstation) seeds into
    /// the high end of its NVRAM. PROM uses it for hostid + Ethernet MAC +
    /// machine type discovery; SunOS exposes it through <c>/dev/openprom</c>.
    /// </summary>
    /// <remarks>
    /// <para>Layout:</para>
    ///  - Byte 0: format version, always 0x01.
    ///  - Byte 1: machine-type byte, per model.
    ///  - Bytes 2..7: Ethernet MAC address. Bytes 2..4 are the Sun OUI (<c>08:00:20</c>); bytes 5..7 are the per-host suffix.
    ///  - Bytes 8..11: manufacture date (BCD century, year, month, day).
    ///  - Bytes 12..14: serial number, three bytes; the host ID is the machine type and these.
    ///  - Byte 15: checksum, the XOR of bytes 0..14.
    ///  - Bytes 16..31: reserved, outside the checksum.
    /// Sources: the SPARCstation 1+ PROM (ROM Rev. 1.3) checks byte 0 == 1, byte 1 == its
    /// machine type and the XOR of bytes 0..14 == byte 15, and prints "The IDPROM checksum is
    /// incorrect." otherwise; the Sun idprom header has the same fields (idp_serialnum[3],
    /// idp_checksum "xor of everything else", 16 reserved bytes "excluded from the checksum").
    /// The PROM also prints "Serial #" from bytes 12..14.
    ///
    /// <para>Static-only — no chip state. The Sun-4c / Sun-4m machines call
    /// <see cref="Format"/> once at construction time and copy the result
    /// into the top 32 bytes of the Mostek timekeeper NVRAM (MK48T02 / T08).</para>
    /// </remarks>
    public static class SunIdpromBlob
    {
        /// <summary>The Sun-assigned Organizationally Unique Identifier for every Sun-built Ethernet adapter: <c>08:00:20</c>.</summary>
        public static readonly byte[] SunEthernetOui = new byte[] { 0x08, 0x00, 0x20 };

        /// <summary>Total blob length on every Sun machine.</summary>
        public const int Length = 32;

        /// <summary>
        /// Build a 32-byte IDPROM blob with a Sun MAC prefix and a stable
        /// hostid suffix. The checksum at byte 15 is computed automatically;
        /// callers do not need to populate it.
        /// </summary>
        /// <param name="machineType">Per-model machine-type byte (e.g. 0x55 for SPARCstation 2). Stored at byte 1.</param>
        /// <param name="hostIdSuffix">Three-byte host-id suffix (bytes 5..7 of the MAC and bytes 12..14 of the serial). Defaults to a stable emulator-default suffix.</param>
        /// <param name="manufactureYear">Two-digit year (e.g. 95 for 1995). Defaults to 95.</param>
        /// <param name="manufactureMonth">1..12.</param>
        /// <param name="manufactureDay">1..31.</param>
        /// <returns>A freshly-allocated 32-byte array with the checksum byte set.</returns>
        public static byte[] Format(
            byte machineType,
            byte[]? hostIdSuffix = null,
            int manufactureYear = 95,
            int manufactureMonth = 1,
            int manufactureDay = 1)
        {
            byte[] suffix = hostIdSuffix ?? new byte[] { 0xDE, 0xAD, 0x01 };
            if (suffix.Length != 3)
                throw new ArgumentException("hostIdSuffix must be exactly 3 bytes.", nameof(hostIdSuffix));

            byte[] blob = new byte[Length];

            blob[0] = 0x01;                  // Format version
            blob[1] = machineType;

            // Ethernet MAC: 08:00:20:xx:xx:xx
            blob[2] = SunEthernetOui[0];
            blob[3] = SunEthernetOui[1];
            blob[4] = SunEthernetOui[2];
            blob[5] = suffix[0];
            blob[6] = suffix[1];
            blob[7] = suffix[2];

            // Date of manufacture (BCD): century, year, month, day.
            blob[8] = 0x19;                  // Century (BCD)
            blob[9] = ToBcd((byte)(manufactureYear % 100));
            blob[10] = ToBcd((byte)manufactureMonth);
            blob[11] = ToBcd((byte)manufactureDay);

            // Serial number, three bytes: the same as the MAC suffix, so the host ID
            // (machine type + serial) and the MAC agree.
            blob[12] = suffix[0];
            blob[13] = suffix[1];
            blob[14] = suffix[2];

            // Checksum: byte 15 = XOR of bytes 0..14. The SS1+ PROM tests exactly this.
            byte sum = 0;
            for (int i = 0; i < 15; i++) sum ^= blob[i];
            blob[15] = sum;

            // Bytes 16..31 are reserved and outside the checksum; they stay zero.

            return blob;
        }

        /// <summary>
        /// Verify that an IDPROM blob has the expected XOR checksum (bytes 0..15 XOR to zero).
        /// </summary>
        /// <param name="blob">A 32-byte IDPROM image.</param>
        /// <returns>True when the blob is well-formed and the checksum is consistent.</returns>
        public static bool VerifyChecksum(byte[] blob)
        {
            if (blob == null || blob.Length < 16) return false;
            byte sum = 0;
            for (int i = 0; i < 16; i++) sum ^= blob[i];
            return sum == 0;
        }

        /// <summary>Convert a binary value in the range 0..99 to a BCD byte.</summary>
        private static byte ToBcd(byte v) => (byte)(((v / 10) << 4) | (v % 10));
    }
}
