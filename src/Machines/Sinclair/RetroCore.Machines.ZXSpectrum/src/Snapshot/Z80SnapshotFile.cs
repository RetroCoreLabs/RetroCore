//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// Parser for the <c>.z80</c> snapshot format — versions 1, 2 and 3 (48K).
    /// Reusable and machine-independent — produces a <see cref="ZXSnapshotState"/>.
    /// </summary>
    /// <remarks>
    /// The 30-byte base header carries the register set in all versions. PC at
    /// bytes 6-7 distinguishes the versions:
    /// <code>
    ///   PC != 0  → version 1: 48K image follows the 30-byte header, optionally
    ///             RLE-compressed (flags1 bit 5), ended by 00 ED ED 00.
    ///   PC == 0  → version 2/3: a 2-byte additional-header length at offset 30,
    ///             the real PC at offset 32, the hardware mode at offset 34, then
    ///             a sequence of memory blocks: [len word][page byte][data].
    /// </code>
    /// Register pairs are stored low-byte first. Compression (v1 whole-image and
    /// each v2/3 block): a run is <c>ED ED count value</c>; single / mismatched ED
    /// bytes are literal. In v2/3 the block length delimits the data (no end
    /// marker); a block length of <c>0xFFFF</c> means 16384 uncompressed bytes.
    ///
    /// 48K page numbers: 4 → $8000-$BFFF, 5 → $C000-$FFFF, 8 → $4000-$7FFF.
    /// A 128K-mode v2/3 image is declined here (the 48K snapshot state can't hold
    /// its 8 banks) — that's a follow-up for the 128K machine.
    /// </remarks>
    public static class Z80SnapshotFile
    {
        private const int BaseHeaderSize = 30;

        /// <summary>Heuristic: a plausible .z80 file is at least the 30-byte base header plus a little data.</summary>
        public static bool LooksLikeZ80(byte[] data) => data != null && data.Length > BaseHeaderSize;

        /// <summary>
        /// Parse a <c>.z80</c> image (v1 / v2 / v3, 48K) into a <see cref="ZXSnapshotState"/>.
        /// </summary>
        /// <param name="data">The raw file bytes.</param>
        /// <returns>The decoded snapshot state.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="data"/> is too small to be a .z80 file.</exception>
        /// <exception cref="NotSupportedException">Thrown for a 128K-mode v2/3 image (needs the 128K machine's banked state).</exception>
        public static ZXSnapshotState Parse(byte[] data)
        {
            if (!LooksLikeZ80(data))
                throw new ArgumentException(".z80 image too small", nameof(data));

            byte flags1 = data[12];
            if (flags1 == 0xFF) flags1 = 1;   // historical quirk: 255 means 1.

            // Registers from the 30-byte base header (identical in every version;
            // only PC differs — set per-version below).
            ZXSnapshotState s = new ZXSnapshotState
            {
                AF = (ushort)((data[0] << 8) | data[1]),
                BC = Word(data, 2),
                HL = Word(data, 4),
                SP = Word(data, 8),
                I = data[10],
                R = (byte)((data[11] & 0x7F) | ((flags1 & 0x01) << 7)),
                DE = Word(data, 13),
                BCalt = Word(data, 15),
                DEalt = Word(data, 17),
                HLalt = Word(data, 19),
                AFalt = (ushort)((data[21] << 8) | data[22]),
                IY = Word(data, 23),
                IX = Word(data, 25),
                IFF1 = data[27] != 0,
                IFF2 = data[28] != 0,
                InterruptMode = data[29] & 0x03,
                Border = (flags1 >> 1) & 0x07
            };

            ushort pc = Word(data, 6);
            if (pc != 0)
            {
                // ── Version 1: single 48K image after the 30-byte header. ──
                s.PC = pc;
                bool compressed = (flags1 & 0x20) != 0;
                if (compressed)
                    DecompressV1(data, BaseHeaderSize, s.Ram48k);
                else
                    Array.Copy(data, BaseHeaderSize, s.Ram48k, 0,
                        Math.Min(ZXSnapshotState.Ram48kSize, data.Length - BaseHeaderSize));
                return s;
            }

            // ── Version 2/3: extended header + memory blocks. ──
            int addlLen = Word(data, 30);
            int headerEnd = 32 + addlLen;       // base(30) + len word(2) + additional header
            if (headerEnd > data.Length)
                throw new ArgumentException(".z80 extended header runs past end of file", nameof(data));

            s.PC = Word(data, 32);

            byte hwMode = data[34];
            bool is128 = addlLen == 23 ? hwMode >= 3 : hwMode >= 4;
            if (is128)
                throw new NotSupportedException(".z80 128K-mode snapshot — load it on the 128K machine (48K state can't hold 8 banks).");

            // Memory blocks: [length word][page byte][data].
            int off = headerEnd;
            while (off + 3 <= data.Length)
            {
                int blockLen = Word(data, off);
                byte page = data[off + 2];
                int dataStart = off + 3;

                int destOff = PageToRamOffset(page);
                bool uncompressed = blockLen == 0xFFFF;
                int consumed = uncompressed ? 0x4000 : blockLen;

                if (destOff >= 0)
                {
                    if (uncompressed)
                    {
                        int n = Math.Min(0x4000, data.Length - dataStart);
                        if (n > 0) Array.Copy(data, dataStart, s.Ram48k, destOff, n);
                    }
                    else
                    {
                        DecompressBlock(data, dataStart, blockLen, s.Ram48k, destOff);
                    }
                }
                // Pages outside the 48K layout (anything but 4/5/8) are skipped.

                off = dataStart + consumed;
            }

            return s;
        }

        private static ushort Word(byte[] d, int offset) => (ushort)(d[offset] | (d[offset + 1] << 8));

        // 48K page → byte offset within the 48 KB RAM image ($4000-based).
        // Page 8 = $4000-$7FFF (screen), 4 = $8000-$BFFF, 5 = $C000-$FFFF.
        private static int PageToRamOffset(byte page)
        {
            switch (page)
            {
                case 8: return 0x0000;   // $4000
                case 4: return 0x4000;   // $8000
                case 5: return 0x8000;   // $C000
                default: return -1;      // not part of the 48K layout
            }
        }

        /// <summary>
        /// Decompress the v1 whole-image RLE stream into <paramref name="dest"/> (49152 bytes).
        /// Run = <c>ED ED count value</c>; the <c>00 ED ED 00</c> end marker stops decoding.
        /// </summary>
        private static void DecompressV1(byte[] src, int start, byte[] dest)
        {
            int di = 0;
            int si = start;
            while (si < src.Length && di < dest.Length)
            {
                byte b = src[si];

                // End marker: 00 ED ED 00.
                if (b == 0x00 && si + 3 < src.Length &&
                    src[si + 1] == 0xED && src[si + 2] == 0xED && src[si + 3] == 0x00)
                {
                    break;
                }

                if (b == 0xED && si + 3 < src.Length && src[si + 1] == 0xED)
                {
                    int count = src[si + 2];
                    byte value = src[si + 3];
                    for (int n = 0; n < count && di < dest.Length; n++) dest[di++] = value;
                    si += 4;
                    continue;
                }

                dest[di++] = b;
                si++;
            }
        }

        /// <summary>
        /// Decompress one v2/3 memory block — exactly <paramref name="srcLen"/> source
        /// bytes (the block length delimits the data; there is no end marker) into the
        /// 16 KB page at <paramref name="destOff"/>. Run = <c>ED ED count value</c>.
        /// </summary>
        private static void DecompressBlock(byte[] src, int srcStart, int srcLen, byte[] dest, int destOff)
        {
            int end = Math.Min(srcStart + srcLen, src.Length);
            int destEnd = Math.Min(destOff + 0x4000, dest.Length);
            int si = srcStart;
            int di = destOff;
            while (si < end && di < destEnd)
            {
                byte b = src[si];
                if (b == 0xED && si + 3 < end && src[si + 1] == 0xED)
                {
                    int count = src[si + 2];
                    byte value = src[si + 3];
                    for (int n = 0; n < count && di < destEnd; n++) dest[di++] = value;
                    si += 4;
                    continue;
                }
                dest[di++] = b;
                si++;
            }
        }
    }
}
