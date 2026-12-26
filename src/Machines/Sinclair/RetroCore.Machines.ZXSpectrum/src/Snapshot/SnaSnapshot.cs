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
    /// Parser for the 48K <c>.sna</c> snapshot format — a 27-byte register header
    /// followed by the 48 KB RAM image. Reusable and machine-independent: it only
    /// produces a <see cref="ZXSnapshotState"/>.
    /// </summary>
    /// <remarks>
    /// Header layout (27 bytes), then 49152 bytes of RAM ($4000-$FFFF):
    /// <code>
    ///   0     I
    ///   1-2   HL'      3-4 DE'    5-6 BC'    7-8 AF'
    ///   9-10  HL       11-12 DE   13-14 BC   15-16 IY   17-18 IX
    ///   19    IFF2 (bit 2)
    ///   20    R
    ///   21-22 AF       23-24 SP
    ///   25    interrupt mode
    ///   26    border colour
    /// </code>
    /// The .sna format does not store PC directly — it is on the stack. After
    /// loading, PC is popped from (SP) and SP incremented by 2, exactly as a
    /// <c>RETN</c> would. All multi-byte values are little-endian.
    /// </remarks>
    public static class SnaSnapshot
    {
        /// <summary>Total size of a valid 48K .sna file (27-byte header + 49152 RAM).</summary>
        public const int FileSize = 27 + ZXSnapshotState.Ram48kSize;

        /// <summary>True when <paramref name="data"/> is the right length for a 48K .sna.</summary>
        public static bool IsSnaImage(byte[] data) => data != null && data.Length == FileSize;

        /// <summary>
        /// Parse a 48K <c>.sna</c> image into a <see cref="ZXSnapshotState"/>.
        /// </summary>
        /// <param name="data">The raw file bytes.</param>
        /// <returns>The decoded snapshot state.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="data"/> is not a valid 48K .sna image.</exception>
        public static ZXSnapshotState Parse(byte[] data)
        {
            if (!IsSnaImage(data))
                throw new ArgumentException($".sna image must be exactly {FileSize} bytes (was {data?.Length ?? 0})", nameof(data));

            ZXSnapshotState s = new ZXSnapshotState
            {
                I = data[0],
                HLalt = Word(data, 1),
                DEalt = Word(data, 3),
                BCalt = Word(data, 5),
                AFalt = Word(data, 7),
                HL = Word(data, 9),
                DE = Word(data, 11),
                BC = Word(data, 13),
                IY = Word(data, 15),
                IX = Word(data, 17),
                R = data[20],
                AF = Word(data, 21),
                SP = Word(data, 23),
                InterruptMode = data[25] & 0x03,
                Border = data[26] & 0x07
            };

            // IFF2 is bit 2 of byte 19; IFF1 mirrors it for a snapshot restore.
            s.IFF2 = (data[19] & 0x04) != 0;
            s.IFF1 = s.IFF2;

            // 48 KB RAM image follows the 27-byte header.
            Array.Copy(data, 27, s.Ram48k, 0, ZXSnapshotState.Ram48kSize);

            // PC is on the stack — pop it and adjust SP (the .sna "RETN" convention).
            ushort sp = s.SP;
            byte lo = ReadRam(s, sp);
            byte hi = ReadRam(s, (ushort)(sp + 1));
            s.PC = (ushort)(lo | (hi << 8));
            s.SP = (ushort)(sp + 2);

            return s;
        }

        private static ushort Word(byte[] d, int offset) => (ushort)(d[offset] | (d[offset + 1] << 8));

        // Read a byte from the snapshot's RAM image by absolute bus address ($4000-$FFFF).
        private static byte ReadRam(ZXSnapshotState s, ushort address)
        {
            int idx = address - ZXSnapshotState.RamBase;
            if (idx < 0 || idx >= s.Ram48k.Length) return 0;
            return s.Ram48k[idx];
        }
    }
}
