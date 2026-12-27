//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND500.Helpers.Headers
{
    public class HelperBase
    {
        #region Constants

        public const uint UNIVERSAL_LINKLOCK = 0xFFFFFFFF; // Universal link lock (0xFFFFFFFF or 0x0000FFFF both valid)
        public const uint PAGE_SIZE = 2048; // ND-500 page size is 2048 bytes (2KB)
        public const uint HEADER_SIZE = PAGE_SIZE * 2; // 4KB header (2 pages, octal 00000-10000 = 4096 bytes)
        public const uint MAX_SEGMENTS = 32;
        public const long MAX_DOM_SIZE = 128 * 1024 * 1024; // 128 MB
        public const uint MAX_INDIRECT_SEGMENTS = 32;


        // NAME POOL
        public const uint NAME_POOL_END = 4096; // Octal 10000 (end of page 1)
        public const uint NAME_POOL_START_DOM = 2388; // Octal 4524		(Start NAME POOL address for DOM file)
        public const uint NAME_POOL_START_SEGMENT = 0x454; // Octal 2124 (Start NAME POOL address for SEG file)

        // Segment linking limits
        public const int MAX_LINKED_SEGMENTS = 32;
        public const int MAX_N100_SEGMENTS = 10;
        public const long MAX_SEG_SIZE = 128 * 1024 * 1024; // 128 MB
        #endregion


        public byte Load8(byte[] data, int offset)
        {
            return (byte)(data[offset]);
        }

        public ushort Load16(byte[] data, int offset)
        {
            // ND-500 is big-endian: first byte is MSB
            return (ushort)((data[offset] << 8) | data[offset + 1]);
        }

        public uint Load32(byte[] data, int offset)
        {
            // ND-500 is big-endian: first byte is MSB
            return (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
        }



        public string ResolveName(byte[] data, uint min, uint max, bool isSegment = false)
        {

            // NAME POOL for SINTRAN III file name references and other test strings are at the end of the header, but DOM and SEG file has different size
            uint poolStart = isSegment ? NAME_POOL_START_SEGMENT : NAME_POOL_START_DOM;
            uint poolSize = NAME_POOL_END - poolStart;

            if (min == 0 || max == 0 || min >= max || max > poolSize)
                return string.Empty;

            int nameLength = (int)(max - min);
            if (nameLength <= 0 || nameLength > poolSize)
                return string.Empty;
            byte[] nameBytes = new byte[nameLength];

            Array.Copy(data, poolStart + min, nameBytes, 0, nameLength);

            // Names are typically ASCII encoded
            return Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
        }
    }
}
