//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500SegmentPreloader.cs
// PURPOSE: The P3 interim content path - pre-load a PSEG/DSEG byte image into
//          ND-500 memory THROUGH THE REAL 3022, the exact way SINTRAN's
//          swapper places content: chunked 14B RESIWR mailbox messages
//          (dest = ND-500 byte address at HW 7/10B, source = ND-100 word
//          address at HW 11B/12B, NRBYT at HW 13B - microcode-verified layout,
//          MICROCODE-ANSWER-INIT-SAMSON-AND-13B-2026-07-17.md).
//          PLACE itself transfers NO bytes (SGLOA carve 2026-08-03) - content
//          arrives only via this 14B path or demand paging, which is why a
//          test that wants a runnable image "after PLACE" drives this.
// ============================================================================

using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Drives chunked 14B ResidentWrite messages through a live NDBusND500IF,
    /// SINTRAN-swapper style. Test-side only - the product path exercised is
    /// the real mailbox engine, no backdoor writes.
    /// </summary>
    internal static class Nd500SegmentPreloader
    {
        /// <summary>
        /// Pre-loads <paramref name="image"/> into ND-500 memory at
        /// <paramref name="nd500ByteAddress"/> (window-relative, ND-500 addr 0
        /// = MPM window start - live MEM-CONF convention).
        /// </summary>
        /// <param name="nd500IF">The live 3022 with an attached CPU/MPM.</param>
        /// <param name="msgByteOffset">Window-relative byte offset of the scratch message block (reused per chunk).</param>
        /// <param name="stagingByteOffset">Window-relative byte offset of the staging buffer (chunkBytes big).</param>
        /// <param name="nd500ByteAddress">ND-500 destination byte address.</param>
        /// <param name="image">The segment bytes (big-endian byte order preserved: image[0] lands at the destination address).</param>
        /// <param name="chunkBytes">Bytes per 14B message (SINTRAN uses page-sized transfers; 2048 = one ND-500 page).</param>
        /// <remarks>
        /// The microcode rounds NRBYT up to full 32-bit words, so up to 3 bytes
        /// past the image end are written as zero padding - same as the real
        /// copy engine. Segments are page-granular in reality, so this is moot
        /// for real images.
        /// </remarks>
        public static void Preload(NDBusND500IF nd500IF, uint msgByteOffset, uint stagingByteOffset,
                                   uint nd500ByteAddress, byte[] image, int chunkBytes = 2048)
        {
            uint stagingWordAddr = (nd500IF.SharedMemoryStart + stagingByteOffset) >> 1;
            uint msgWordAddr = (nd500IF.SharedMemoryStart + msgByteOffset) >> 1;

            for (int done = 0; done < image.Length; done += chunkBytes)
            {
                int n = image.Length - done;
                if (n > chunkBytes) n = chunkBytes;

                // Stage the chunk as big-endian ND words (byte at the lower
                // address = high byte of the word - proven by the R1 fetch
                // test: staged word 0xAD01 -> FetchVirtualMemory reads 0xAD).
                for (int i = 0; i < n; i += 2)
                {
                    int hi = image[done + i];
                    int lo = (i + 1 < n) ? image[done + i + 1] : 0;
                    nd500IF.WriteSharedMemoryWord(stagingByteOffset + (uint)i, (ushort)((hi << 8) | lo));
                }
                // Zero the round-up tail (the engine copies (NRBYT+3)&~3 bytes).
                for (int i = n; i < ((n + 3) & ~3); i += 2)
                {
                    nd500IF.WriteSharedMemoryWord(stagingByteOffset + (uint)i, 0);
                }

                // 14B RESIWR message (offsets per the microcode-verified layout)
                uint dest = nd500ByteAddress + (uint)done;
                nd500IF.WriteSharedMemoryWord(msgByteOffset + 0, 0xFFFF); // LINK = -1
                nd500IF.WriteSharedMemoryWord(msgByteOffset + 2, 0xFFFF);
                nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
                nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.ResidentWrite);
                nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N500A * 2), (ushort)(dest >> 16));
                nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N500A_LO * 2), (ushort)(dest & 0xFFFF));
                nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(stagingWordAddr >> 16));
                nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(stagingWordAddr & 0xFFFF));
                nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.MCNO * 2), (ushort)n);

                // ACT50 (MAR MS-first, LCON5 activate+int-enable), then TERM5 -
                // the SINTRAN per-message rhythm.
                nd500IF.Write(1, (ushort)((msgWordAddr >> 16) & 0xFF));
                nd500IF.Write(1, (ushort)(msgWordAddr & 0xFFFF));
                nd500IF.Write(5, 5);

                ushort sta = (ushort)(nd500IF.ReadSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);
                Assert.That(sta, Is.EqualTo((ushort)N5MessageStatus.Answer),
                    $"14B chunk @+{done} must be ANSWERed(3) - a 5ERANSWER here is a lost download");

                nd500IF.Write(7, 0); // TERM5: release the lock for the next chunk
            }
        }
    }
}
