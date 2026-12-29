//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    // The bits that say which pages were used and which were written.
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // PAGE TABLE BIT MANAGEMENT (PGU/WIP)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get PGU (Page Global Used) bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.20 (RPGU)
        /// </summary>
        /// <summary>
        /// How many times ND-500 code has READ or CLEARED a PGU/WIP bit through the
        /// RPGU/RWIP/ZPGU/ZWIP instructions.
        ///
        /// WHY THIS IS COUNTED. These bits live in emulator-local BitArrays, not in the
        /// WIP/PGU table in shared memory. That is self-consistent ONLY IF whoever needs them
        /// asks through these instructions. SINTRAN's swapper decides two things with them -
        /// which page to evict (PGU) and whether it must be written back first (WIP) - and on
        /// the NC-A06 lane it evicted a page the program was actively writing and never saved
        /// its contents, which is exactly what "every page looks unused and unmodified" would
        /// produce. If this counter stays ZERO across a run where the swapper is clearly
        /// making eviction decisions, then it is NOT reading our bits, and the bits are
        /// set-but-never-read.
        /// </summary>
        public long PguWipBitQueries;

        public bool GetPGUBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber >= pguBits.Length)
                return false;
            return pguBits.Get((int)pageNumber);
        }

        /// <summary>
        /// Set PGU (Page Global Used) bit for a physical page
        /// Called automatically by hardware on page access
        /// </summary>
        public void SetPGUBit(uint pageNumber)
        {
            if (pageNumber < pguBits.Length)
                pguBits.Set((int)pageNumber, true);
        }

        /// <summary>
        /// Clear PGU bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.21 (ZPGU)
        /// </summary>
        public void ClearPGUBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber < pguBits.Length)
                pguBits.Set((int)pageNumber, false);
        }

        /// <summary>
        /// Clear all PGU bits
        /// Reference: f:\instructions.md Chapter 16.22 (CPGU)
        /// </summary>
        public void ClearAllPGUBits()
        {
            pguBits.SetAll(false);
        }

        /// <summary>
        /// Get WIP (Write In Page) bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.17 (RWIP)
        /// </summary>
        public bool GetWIPBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber >= wipBits.Length)
                return false;
            return wipBits.Get((int)pageNumber);
        }

        /// <summary>
        /// Set WIP (Write In Page) bit for a physical page
        /// Called automatically by hardware on page write
        /// </summary>
        public void SetWIPBit(uint pageNumber)
        {
            if (pageNumber < wipBits.Length)
                wipBits.Set((int)pageNumber, true);
        }

        /// <summary>
        /// Clear WIP bit for a physical page
        /// Reference: f:\instructions.md Chapter 16.18 (ZWIP)
        /// </summary>
        public void ClearWIPBit(uint pageNumber)
        {
            PguWipBitQueries++;
            if (pageNumber < wipBits.Length)
                wipBits.Set((int)pageNumber, false);
        }

        /// <summary>
        /// Clear all WIP bits
        /// Reference: f:\instructions.md Chapter 16.19 (CWIP)
        /// </summary>
        public void ClearAllWIPBits()
        {
            wipBits.SetAll(false);
        }
    }
}
