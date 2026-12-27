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
        /// SFACC
        /// Code 237 (octal) = 159 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the access protection for a file. You should specify the access for yourself, friends, and othe
        ///
        /// Input Parameters:
        ///   fileName - Buffer address containing file name.
        ///   publicAccess - Public access. N or combination of R,W,A,C,D.
        ///   friendAccess - Friend access. N or combination of R,W,A,C,D.
        ///   ownAccess - Own access. N or combination of R,W,A,C,D.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult SFACC(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint fileName = (argCount > 0) ? argAddresses[0] : 0; // Buffer address for file name.
            uint publicAccess = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Public access flags.
            uint friendAccess = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Friend access flags.
            uint ownAccess = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Own access flags.

            Logger.Log($"MON 237B [SFACC / SetFileAccess]: fileName=0x{fileName:X}, publicAccess={publicAccess}, friendAccess={friendAccess}, ownAccess={ownAccess} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement SFACC logic
            // Sets the access protection for a file. You should specify the access for yourself, friends, and othe

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(159, "SFACC", argCount, argAddresses);
        }
    }
}

#endif
