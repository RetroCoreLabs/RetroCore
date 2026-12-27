//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// IOFIX
        /// Code 404 (octal) = 260 decimal
        /// </summary>
        ///
        /// Function:
        /// Fixes an address area in a domain in physical memory. The memory area can be used for later input an
        ///
        /// Input Parameters:
        ///   buffer - Start address in the domain.
        ///   sizeOfArea - Number of bytes to fix.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult IOFIX(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint buffer = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Start address in the domain.
            uint sizeOfArea = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Number of bytes to fix.

            Logger.Log($"MON 404B [IOFIX / FixMemoryForIO]: Buffer=0x{buffer:X}, Size={sizeOfArea} -> NotImplemented", Logger.LogLevel.Machine);

            // TODO: Implement IOFIX logic
            // Fixes an address area in a domain in physical memory. The memory area can be used for later input an

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(260, "IOFIX", argCount, argAddresses);
        }
    }
}

#endif
