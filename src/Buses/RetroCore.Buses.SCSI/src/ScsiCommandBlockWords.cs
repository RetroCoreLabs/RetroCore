//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// A SCSI command block (the bytes of one COMMAND phase) in words: the logical unit, the block
    /// address and the length, for the trace. Worked out only when the trace is read.
    /// </summary>
    /// <remarks>
    /// <para>Every layout here was read in the SCSI-2 draft X3T9.2/375R revision 10L, the text
    /// approved as X3.131-1994 (copy in the media Downloads folder <c>scsi-2</c>):</para>
    /// <list type="bullet">
    /// <item><description>Section 7.2.1: the group code (the operation code's top three bits) gives the
    /// length: group 0 six bytes, groups 1 and 2 ten, group 5 twelve; groups 3 and 4 are reserved and
    /// 6 and 7 vendor-specific, so their bytes are only shown.</description></item>
    /// <item><description>Tables 21-23 and section 7.2.2: byte 1 bits 7-5 hold the logical unit in
    /// every six-, ten- and twelve-byte block.</description></item>
    /// <item><description>Table 122 READ(6) and table 144 WRITE(6): bits 4-0 of byte 1 and bytes 2-3
    /// the 21-bit block address, byte 4 the transfer length, where 0 means 256 blocks (7.2.4).</description></item>
    /// <item><description>Table 123 READ(10) and the WRITE(10) table of 9.2.21: bytes 2-5 the block
    /// address, bytes 7-8 the transfer length, where 0 means no data (7.2.4).</description></item>
    /// <item><description>Table 304 READ(12) and table 316 WRITE(12): bytes 2-5 the block address,
    /// bytes 6-9 the transfer length.</description></item>
    /// <item><description>Table 124 READ CAPACITY: bytes 2-5 the block address, byte 8 bit 0 PMI.</description></item>
    /// <item><description>Table 44 INQUIRY: byte 1 bit 0 EVPD, byte 2 the page code, byte 4 the
    /// allocation length. Table 64 REQUEST SENSE: byte 4 the allocation length.</description></item>
    /// <item><description>Table 25: the last byte is the control byte; bit 0 is Link, bit 1 Flag.</description></item>
    /// </list>
    /// </remarks>
    internal static class ScsiCommandBlockWords
    {
        /// <summary>
        /// The length a command block of this operation code has, from its group code; 0 when the
        /// group is reserved or vendor-specific (SCSI-2 7.2.1).
        /// </summary>
        /// <param name="operationCode">The block's first byte.</param>
        /// <returns>6, 10, 12, or 0 when the standard does not fix it.</returns>
        internal static int StandardLength(byte operationCode)
        {
            switch (operationCode >> 5)
            {
                case 0: return 6;
                case 1:
                case 2: return 10;
                case 5: return 12;
                default: return 0;
            }
        }

        /// <summary>
        /// The block's fields in words, without the operation's name, followed by the raw bytes,
        /// for example <c>logical unit 0, block 1, 1 block [08 00 00 01 01 00]</c>.
        /// </summary>
        /// <param name="block">The bytes of the COMMAND phase as kept (at most 16).</param>
        /// <param name="handedOver">How many bytes the phase carried; more than <paramref name="block"/> holds when it was longer than 16.</param>
        /// <returns>The words.</returns>
        internal static string Describe(ReadOnlySpan<byte> block, int handedOver)
        {
            StringBuilder sb = new StringBuilder();
            if (block.Length > 0)
            {
                Fields(block, sb);
            }
            if (sb.Length > 0)
            {
                sb.Append(' ');
            }
            sb.Append('[');
            for (int i = 0; i < block.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(block[i].ToString("X2", CultureInfo.InvariantCulture));
            }
            if (handedOver > block.Length)
            {
                sb.Append(" ... ").Append(handedOver.ToString(CultureInfo.InvariantCulture)).Append(" bytes in all");
            }
            sb.Append(']');
            return sb.ToString();
        }

        // The fields; nothing when the block is not as long as its group says (then only the bytes
        // are shown, with "not the standard length").
        private static void Fields(ReadOnlySpan<byte> b, StringBuilder sb)
        {
            byte code = b[0];
            int length = StandardLength(code);
            if (length == 0)
            {
                sb.Append(code >> 5 >= 6 ? "vendor-specific group, bytes only" : "reserved group, bytes only");
                return;
            }
            if (b.Length != length)
            {
                sb.Append(b.Length.ToString(CultureInfo.InvariantCulture)).Append(" bytes, not the ")
                  .Append(length.ToString(CultureInfo.InvariantCulture)).Append(" this group has");
                return;
            }

            sb.Append("logical unit ").Append((b[1] >> 5).ToString(CultureInfo.InvariantCulture));
            switch (code)
            {
                case 0x08:   // READ(6)
                case 0x0A:   // WRITE(6)
                    {
                        uint lba = ((uint)(b[1] & 0x1F) << 16) | ((uint)b[2] << 8) | b[3];
                        int blocks = b[4] == 0 ? 256 : b[4];
                        AppendBlock(sb, lba);
                        AppendBlocks(sb, blocks);
                        break;
                    }
                case 0x28:   // READ(10)
                case 0x2A:   // WRITE(10)
                    AppendBlock(sb, Big32(b, 2));
                    AppendBlocks(sb, (b[7] << 8) | b[8]);
                    break;
                case 0xA8:   // READ(12)
                case 0xAA:   // WRITE(12)
                    AppendBlock(sb, Big32(b, 2));
                    AppendBlocks(sb, Big32(b, 6));
                    break;
                case 0x25:   // READ CAPACITY
                    AppendBlock(sb, Big32(b, 2));
                    sb.Append(", PMI ").Append((b[8] & 1).ToString(CultureInfo.InvariantCulture));
                    break;
                case 0x12:   // INQUIRY
                    sb.Append(", EVPD ").Append((b[1] & 1).ToString(CultureInfo.InvariantCulture))
                      .Append(", page ").Append(b[2].ToString("X2", CultureInfo.InvariantCulture)).Append('h');
                    AppendAllocation(sb, b[4]);
                    break;
                case 0x03:   // REQUEST SENSE
                    AppendAllocation(sb, b[4]);
                    break;
            }

            byte control = b[length - 1];
            if ((control & 1) != 0)
            {
                sb.Append((control & 2) != 0 ? ", linked with flag" : ", linked");
            }
        }

        private static uint Big32(ReadOnlySpan<byte> b, int at)
        {
            return ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3];
        }

        private static void AppendBlock(StringBuilder sb, uint lba)
        {
            sb.Append(", block ").Append(lba.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendBlocks(StringBuilder sb, long blocks)
        {
            if (blocks == 0)
            {
                sb.Append(", 0 blocks (no data)");
                return;
            }
            sb.Append(", ").Append(blocks.ToString(CultureInfo.InvariantCulture)).Append(blocks == 1 ? " block" : " blocks");
        }

        private static void AppendAllocation(StringBuilder sb, int bytes)
        {
            sb.Append(", up to ").Append(bytes.ToString(CultureInfo.InvariantCulture)).Append(bytes == 1 ? " byte back" : " bytes back");
        }
    }
}
