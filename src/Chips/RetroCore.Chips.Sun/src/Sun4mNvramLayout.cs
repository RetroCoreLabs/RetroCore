//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /*
        Sun-4m NVRAM layout helper.

        OpenBIOS expects the M48T08 NVRAM (8 KiB) to be laid out:

            0x0000..0x1FCF  CHRP NVRAM partitions
                            (OpenBIOS reads via nvconf_init for boot-device / boot-file)
                            Each partition has a 16-byte header:
                              uint8_t signature       (0x70=system, 0x7F=free)
                              uint8_t checksum        (sum of header bytes ex signature)
                              uint16_t length_div16   (BE, partition size / 16)
                              char name[12]           (NUL-padded ASCII)

            0x1FD0..0x1FD7  reserved / unused

            0x1FD8..0x1FEF  Sun IDPROM (16 bytes — `struct Sun_nvram`):
                              +0  type     = 0x01
                              +1  machine_id
                              +2..+7  MAC address (08:00:20:xx:xx:xx)
                              +8..+11 date of manufacture
                              +12..+14 hostid (remaining 3 bytes)
                              +15 checksum (XOR of bytes 0..14)

            0x1FF0..0x1FFF  Clock + control registers (battery-backed TOD,
                            managed at runtime by Mostek48T08)

        References:
            CHRP NVRAM partition format; Sun NVRAM / IDPROM layout
            http://www.squirrel.com/squirrel/sun-nvram-hostid.faq.html

        Note: the legacy <see cref="SunIdpromBlob"/> writes a 32-byte
        Sun-3-style IDPROM at offset 0. That layout is NOT what Sun-4m
        OpenBIOS reads — Sun-4m uses this helper instead.
    */

    /// <summary>
    /// Seeds a Mostek MK48T08 NVRAM (8 KiB) with the layout OpenBIOS expects for
    /// Sun-4m machines: CHRP system + free partitions for OpenBIOS firmware
    /// variables at the bottom, and a 16-byte Sun IDPROM struct at offset
    /// <c>0x1FD8</c>. Clock registers at <c>0x1FF0..0x1FFF</c> remain
    /// untouched.
    /// </summary>
    public static class Sun4mNvramLayout
    {
        private const int NvramSize = 0x1FF0;            // 8176 bytes (clock starts at 0x1FF0)
        private const int SystemPartitionMaxLen = 0x1FD0;
        private const int IdpromOffset = 0x1FD8;
        private const int IdpromSize = 16;

        private const byte ChrpPartSystem = 0x70;
        private const byte ChrpPartFree = 0x7F;

        /// <summary>
        /// Seed <paramref name="nvramData"/> (length ≥ 0x1FF0) with the OpenBIOS
        /// Sun-4m layout. <paramref name="machineId"/> is the IDPROM
        /// machine-type byte (0x80 = SS-5, 0x72 = SS-10, 0x71 = SS-20, etc.).
        /// <paramref name="macAddress"/> is the 6-byte Ethernet MAC the
        /// machine reports; if null, a fixed Sun-prefix default
        /// (08:00:20:00:00:00) is used.
        /// <paramref name="envVars"/> is an optional list of OpenBIOS CHRP
        /// environment variables (e.g. "input-device=keyboard",
        /// "output-device=screen") written into the system partition data
        /// area as NUL-terminated "name=value" strings per the format
        /// OpenBIOS's <c>nvram-load-configs</c> reads
        /// (openbios/forth/admin/nvram.fs:243-255). When null/empty the
        /// partition holds a single end-of-list NUL and OpenBIOS falls
        /// through to fw_cfg defaults.
        /// </summary>
        public static void Seed(byte[] nvramData, byte machineId, byte[]? macAddress = null, System.Collections.Generic.IList<string>? envVars = null)
        {
            if (nvramData == null) throw new ArgumentNullException(nameof(nvramData));
            if (nvramData.Length < NvramSize)
                throw new ArgumentException(
                    $"NVRAM buffer too small for Sun-4m layout (need ≥ {NvramSize}, got {nvramData.Length})",
                    nameof(nvramData));

            // Clear the writable region (preserve clock regs 0x1FF0..0x1FFF
            // — Mostek48T08 manages those at runtime).
            for (int i = 0; i < NvramSize; i++) nvramData[i] = 0;

            // ── CHRP system partition (OpenBIOS firmware variables) ──
            // The simplest possible system partition: header + a single
            // NUL terminator + padding to 16-byte align. OpenBIOS parses
            // the header, validates the checksum, walks variables, sees
            // the NUL terminator immediately, treats the partition as
            // empty — uses fw_cfg defaults instead. This is enough to
            // pass `nvconf_init` without it stalling on bad headers.
            ChrpPartitionHeader systemHdr = new ChrpPartitionHeader
            {
                Signature = ChrpPartSystem,
                Name = "system",
                LengthBytes = SystemPartitionMaxLen,   // full bottom region
            };
            WritePartitionHeader(nvramData, 0, systemHdr);

            // ── CHRP environment variables in the partition data area ──
            // Format (openbios/forth/admin/nvram.fs:243-255 nvram-load-configs):
            //   "name=value\0name=value\0...\0" — each entry NUL-terminated,
            //   end of list = empty string (extra trailing NUL).
            // Without any entries, just one NUL at +0x10 marks the empty
            // list and OpenBIOS falls through to fw_cfg defaults.
            int writeOffset = 0x10;
            int maxOffset = SystemPartitionMaxLen - 1; // reserve one byte for end-of-list NUL
            if (envVars != null)
            {
                for (int ei = 0; ei < envVars.Count; ei++)
                {
                    string entry = envVars[ei];
                    if (string.IsNullOrEmpty(entry)) continue;
                    int needed = System.Text.Encoding.ASCII.GetByteCount(entry) + 1; // +NUL
                    if (writeOffset + needed > maxOffset)
                        throw new ArgumentException("CHRP env-var list does not fit in the system partition data area", nameof(envVars));
                    int written = System.Text.Encoding.ASCII.GetBytes(entry, 0, entry.Length, nvramData, writeOffset);
                    writeOffset += written;
                    nvramData[writeOffset++] = 0; // entry terminator
                }
            }
            nvramData[writeOffset] = 0; // end-of-list marker

            // ── CHRP free partition (none — system fills the bottom) ──
            // OpenBIOS only requires one partition to validate; the
            // simplest valid layout puts the system partition across the
            // whole bottom area. No separate free partition needed.

            // ── Sun IDPROM at 0x1FD8 (16-byte Sun_nvram struct) ──
            byte[] mac = macAddress ?? new byte[]
            {
                0x08, 0x00, 0x20,                       // Sun OUI
                0x12, 0x34, 0x56,                       // serial (arbitrary)
            };
            if (mac.Length != 6)
                throw new ArgumentException("MAC address must be 6 bytes", nameof(macAddress));

            nvramData[IdpromOffset + 0] = 0x01;         // type
            nvramData[IdpromOffset + 1] = machineId;    // machine_id
            for (int i = 0; i < 6; i++)
                nvramData[IdpromOffset + 2 + i] = mac[i]; // MAC

            // Date of manufacture (any reasonable value; 0 is used).
            nvramData[IdpromOffset + 8] = 0;
            nvramData[IdpromOffset + 9] = 0;
            nvramData[IdpromOffset + 10] = 0;
            nvramData[IdpromOffset + 11] = 0;

            // Last 3 bytes of hostid = last 3 bytes of MAC (per Sun convention).
            nvramData[IdpromOffset + 12] = mac[3];
            nvramData[IdpromOffset + 13] = mac[4];
            nvramData[IdpromOffset + 14] = mac[5];

            // Checksum = XOR of bytes 0..14.
            byte sum = 0;
            for (int i = 0; i < 15; i++) sum ^= nvramData[IdpromOffset + i];
            nvramData[IdpromOffset + 15] = sum;
        }

        // ── CHRP partition header writer ────────────────────────────────

        private struct ChrpPartitionHeader
        {
            public byte Signature;
            public string Name;                          // 12-char NUL-padded
            public int LengthBytes;                      // multiples of 16
        }

        private static void WritePartitionHeader(byte[] data, int offset, ChrpPartitionHeader hdr)
        {
            // 16-byte header: sig + checksum + len_div16 (BE) + name[12].
            data[offset + 0] = hdr.Signature;
            data[offset + 1] = 0;                        // checksum slot — computed below
            int lenDiv16 = hdr.LengthBytes >> 4;
            data[offset + 2] = (byte)(lenDiv16 >> 8);    // BE high
            data[offset + 3] = (byte)(lenDiv16 & 0xFF);  // BE low
            byte[] nameBytes = System.Text.Encoding.ASCII.GetBytes(hdr.Name);
            int nameLen = nameBytes.Length > 12 ? 12 : nameBytes.Length;
            for (int i = 0; i < 12; i++)
                data[offset + 4 + i] = i < nameLen ? nameBytes[i] : (byte)0;

            // Checksum: per the CHRP NVRAM partition format —
            //   sum = signature; then add bytes [2..15] with carry-wrap to 8 bits.
            unchecked
            {
                int sum = data[offset + 0];
                for (int i = 0; i < 14; i++)
                {
                    sum += data[offset + 2 + i];
                    sum = (sum + ((sum & 0xFF00) >> 8)) & 0xFF;
                }
                data[offset + 1] = (byte)(sum & 0xFF);
            }
        }
    }
}
