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

namespace RetroCore.CPU.ND100.Lib
{

    public static class Parity
    {
        static public byte[] oddParity = new byte[]
        {
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            1,0,0,1,0,1,1,0,0,1,1,0,1,0,0,1,
            0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0
        };

        /// <summary>
        /// Add bit 7 when neccesary to make the byte conform to even parity
        /// </summary>
        /// <param name="byte7">The byte to fix</param>
        /// <returns>Returns the byte with odd parity</returns>
        static public byte FixOddParity(byte byte7)
        {
            byte byte8 = byte7;

            if (oddParity[byte7] == 1)
            {
                byte8 |= (byte)(1 << 7);
            }

            return byte8;
        }

        /// <summary>
        /// Add bit 7 when neccesary to make the byte conform to even parity
        /// </summary>
        /// <param name="byte7buf">Buffer to fix</param>
        static public void FixOddParity(byte[] byte7buf)
        {
            for (int i = 0; i < byte7buf.Length; i++)
            {
                byte7buf[i] = FixOddParity(byte7buf[i]);
            }
        }

        /// <summary>
        /// Remove bit 7 (the parity bit)
        /// </summary>
        /// <param name="byte7buf">Buffer to be stripped from bit 7</param>
        static public void RemoveParity(byte[] byte7buf)
        {
            for (int i = 0; i < byte7buf.Length; i++)
            {
                byte7buf[i] = (byte)(byte7buf[i] & 0x7F);
            }
        }

        /// <summary>
        /// Return true if the 'data' is odd parity
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        static public bool IsOddParity(byte data)
        {
            return (oddParity[data] == 1);
        }
    }
}
