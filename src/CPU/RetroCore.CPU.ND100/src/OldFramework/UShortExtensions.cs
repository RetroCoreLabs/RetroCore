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

namespace RetroCore
{
    public static class UShortExtensions
    {
        public static bool BIT(this ushort value, int bitNo)
        {
            if (bitNo < 0 || bitNo >= 16)
            {
                throw new ArgumentOutOfRangeException(nameof(bitNo), "Bit number must be between 0 and 15.");
            }

            // Use bitwise AND to check if the bit is set
            return (value & 1 << bitNo) != 0;
        }

        public static ushort FlipBIT(this ushort value, int bitNo)
        {
            if (bitNo < 0 || bitNo >= 16)
            {
                throw new ArgumentOutOfRangeException(nameof(bitNo), "Bit number must be between 0 and 15.");
            }

            // Use XOR to flop the mentioned bit
            return (ushort)(value ^ (1 << bitNo));
        }

        public static ushort SetBIT(this ushort value, int bitNo)
        {
            if (bitNo < 0 || bitNo >= 16)
            {
                throw new ArgumentOutOfRangeException(nameof(bitNo), "Bit number must be between 0 and 15.");
            }

            // Use OR to SET the mentioned bit
            return (ushort)(value | (1 << bitNo));
        }

        public static ushort ClearBIT(this ushort value, int bitNo)
        {
            if (bitNo < 0 || bitNo >= 16)
            {
                throw new ArgumentOutOfRangeException(nameof(bitNo), "Bit number must be between 0 and 15.");
            }

            // Use AND to CLEAR the mentioned bit
            return (ushort)(value & ~(1 << bitNo));
        }
    }
}
