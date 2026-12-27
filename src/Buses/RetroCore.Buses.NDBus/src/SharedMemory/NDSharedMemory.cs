//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.SharedMemory
{
    /// <summary>
    /// Shared memory regions for ND-100/ND-500 communication
    /// Implements mailbox protocol and shared data structures
    /// Both CPUs access the SAME physical memory with different addressing
    /// </summary>
    public class NDSharedMemory
    {
        // Shared memory segments
        private readonly byte[] sharedSegment;   // 0x30000000 - 128MB (cache-enabled)
        private readonly byte[] noCacheSegment;  // 0x38000000 - 128MB (cache-disabled)

        // Address constants
        public const uint SHARED_SEG_START = 0x30000000;
        public const uint SHARED_SEG_SIZE = 128 * 1024 * 1024;
        public const uint NO_CACHE_SEG_START = 0x38000000;
        public const uint NO_CACHE_SEG_SIZE = 128 * 1024 * 1024;

        // Mailbox addresses (no-cache segment)
        public const uint TERMINAL_INPUT_BUFFER = 0x3801A8E0;  // ND-100 writes, ND-500 reads
        public const uint TERMINAL_OUTPUT_BUFFER = 0x3801B0E0;  // ND-500 writes, ND-100 reads

        // XMSG ring buffers (shared segment)
        public const uint XMSG_CMD_BUFFER = 0x30000000;  // ND-500 → ND-100
        public const uint XMSG_RESP_BUFFER = 0x30000800;  // ND-100 → ND-500

        // Control structures (shared segment)
        public const uint CLOCK_COUNTER = 0x30001040;  // 50Hz clock tick
        public const uint CONSOLE_INPUT = 0x30001044;  // Console input char
        public const uint CONSOLE_OUTPUT = 0x30001048;  // Console output char

        /// <summary>
        /// Smallest window that still covers every named structure above. The highest is
        /// TERMINAL_OUTPUT_BUFFER at no-cache offset 0x1B0E0, so 1 MB clears them all with room
        /// to spare. Tests should ask for this instead of the full 128 MB - see the constructor.
        /// </summary>
        public const uint TEST_SEG_SIZE = 1 * 1024 * 1024;

        // ACTUAL allocated sizes. The constants above stay at the architectural values (they are
        // part of the address map); these are what was really allocated, and every bounds check
        // uses them - otherwise a smaller window would report addresses as in-range and then
        // index past the end of the array.
        private readonly uint sharedSize;
        private readonly uint noCacheSize;

        /// <summary>
        /// Full-size shared memory: 128 MB cached + 128 MB no-cache, the real machine's map.
        /// </summary>
        public NDSharedMemory() : this(SHARED_SEG_SIZE, NO_CACHE_SEG_SIZE)
        {
        }

        /// <summary>
        /// Shared memory with explicit segment sizes.
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS (2026-07-30). The parameterless constructor allocates 256 MB, and
        /// `new NDSharedMemory()` sits in about a dozen test [SetUp] methods - which run PER TEST.
        /// A full RetroCore.CPU.ND500.Tests run therefore churned hundreds of gigabytes through the
        /// large-object heap. That produced an intermittent failure that MOVED between tests
        /// (a threaded-async test missing its deadline in one run, a memory read-back returning
        /// 0xFFFFFFFF in the next) and passed in isolation every time.
        ///
        /// Tests do not need 256 MB - they touch the mailbox and control structures near the
        /// bottom of each segment. Pass <see cref="TEST_SEG_SIZE"/> instead.
        ///
        /// Deliberately NOT solved by pooling or sharing one buffer between instances: that would
        /// let one test's writes leak into another's, which is a far worse failure than a slow
        /// test run.
        /// </remarks>
        /// <param name="sharedSegmentSize">Bytes for the cache-enabled segment at SHARED_SEG_START.</param>
        /// <param name="noCacheSegmentSize">Bytes for the no-cache segment at NO_CACHE_SEG_START.</param>
        public NDSharedMemory(uint sharedSegmentSize, uint noCacheSegmentSize)
        {
            if (sharedSegmentSize == 0 || sharedSegmentSize > SHARED_SEG_SIZE)
                throw new ArgumentOutOfRangeException(nameof(sharedSegmentSize),
                    $"must be 1..{SHARED_SEG_SIZE} bytes");
            if (noCacheSegmentSize == 0 || noCacheSegmentSize > NO_CACHE_SEG_SIZE)
                throw new ArgumentOutOfRangeException(nameof(noCacheSegmentSize),
                    $"must be 1..{NO_CACHE_SEG_SIZE} bytes");

            sharedSize = sharedSegmentSize;
            noCacheSize = noCacheSegmentSize;
            sharedSegment = new byte[sharedSize];
            noCacheSegment = new byte[noCacheSize];

            Logger.Log(
                $"[NDSharedMemory] Allocated {(sharedSize + noCacheSize) / (1024 * 1024)}MB shared memory "
                + $"({sharedSize / (1024 * 1024)}MB cached + {noCacheSize / (1024 * 1024)}MB no-cache)",
                Logger.LogLevel.Device);
        }

        /// <summary>
        /// Read byte from ND-500 address space
        /// </summary>
        public byte ReadByte(uint nd500Address)
        {
            if (nd500Address >= SHARED_SEG_START &&
                nd500Address < SHARED_SEG_START + sharedSize)
            {
                uint offset = nd500Address - SHARED_SEG_START;
                return sharedSegment[offset];
            }
            else if (nd500Address >= NO_CACHE_SEG_START &&
                     nd500Address < NO_CACHE_SEG_START + noCacheSize)
            {
                uint offset = nd500Address - NO_CACHE_SEG_START;
                return noCacheSegment[offset];
            }

            return 0; // Outside shared memory regions
        }

        /// <summary>
        /// Write byte to ND-500 address space
        /// </summary>
        public void WriteByte(uint nd500Address, byte value)
        {
            if (nd500Address >= SHARED_SEG_START &&
                nd500Address < SHARED_SEG_START + sharedSize)
            {
                uint offset = nd500Address - SHARED_SEG_START;
                sharedSegment[offset] = value;
            }
            else if (nd500Address >= NO_CACHE_SEG_START &&
                     nd500Address < NO_CACHE_SEG_START + noCacheSize)
            {
                uint offset = nd500Address - NO_CACHE_SEG_START;
                noCacheSegment[offset] = value;
            }
        }

        /// <summary>
        /// Read 16-bit word (big-endian for ND-100 compatibility)
        /// </summary>
        public ushort ReadWord16(uint nd500Address)
        {
            byte high = ReadByte(nd500Address);
            byte low = ReadByte(nd500Address + 1);
            return (ushort)((high << 8) | low);
        }

        /// <summary>
        /// Write 16-bit word (big-endian for ND-100 compatibility)
        /// </summary>
        public void WriteWord16(uint nd500Address, ushort value)
        {
            WriteByte(nd500Address, (byte)(value >> 8));
            WriteByte(nd500Address + 1, (byte)(value & 0xFF));
        }

        /// <summary>
        /// Read 32-bit word (little-endian for ND-500)
        /// </summary>
        public uint ReadWord32(uint nd500Address)
        {
            byte b0 = ReadByte(nd500Address);
            byte b1 = ReadByte(nd500Address + 1);
            byte b2 = ReadByte(nd500Address + 2);
            byte b3 = ReadByte(nd500Address + 3);
            return (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
        }

        /// <summary>
        /// Write 32-bit word (little-endian for ND-500)
        /// </summary>
        public void WriteWord32(uint nd500Address, uint value)
        {
            WriteByte(nd500Address, (byte)(value & 0xFF));
            WriteByte(nd500Address + 1, (byte)((value >> 8) & 0xFF));
            WriteByte(nd500Address + 2, (byte)((value >> 16) & 0xFF));
            WriteByte(nd500Address + 3, (byte)((value >> 24) & 0xFF));
        }

        /// <summary>
        /// Convert ND-500 byte address to ND-100 word address
        /// ND-100 uses word addressing (16-bit), ND-500 uses byte addressing (8-bit)
        /// </summary>
        public static uint ND500ToND100Address(uint nd500Address)
        {
            return nd500Address / 2;
        }

        /// <summary>
        /// Convert ND-100 word address to ND-500 byte address
        /// </summary>
        public static uint ND100ToND500Address(uint nd100Address)
        {
            return nd100Address * 2;
        }

        /// <summary>
        /// Clear all shared memory
        /// </summary>
        public void Clear()
        {
            for (int i = 0; i < sharedSegment.Length; i++)
                sharedSegment[i] = 0;

            for (int i = 0; i < noCacheSegment.Length; i++)
                noCacheSegment[i] = 0;
        }
    }
}
