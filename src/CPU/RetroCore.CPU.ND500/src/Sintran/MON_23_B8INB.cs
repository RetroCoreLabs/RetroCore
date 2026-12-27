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
        /// B8INB
        /// Code 23 (octal) = 19 decimal
        /// </summary>
        ///
        /// Function:
        /// Reads 8 bytes from a device. The input is fast, but the monitor call does not apply the defined echo
        ///
        /// Input Parameters:
        ///   logicaldevicenumberSeeappendixB - 
        ///   numberofbytesreadIfthemonitorcallisusedonawordorienteddevicethenumberofwordsisreturned - 
        ///   thestringofbytesread - 
        ///   standardErrorCodeSeeappendixA - 
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult B8INB(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint logicaldevicenumberSeeappendixB = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // 
            uint numberofbytesreadIfthemonitorcallisusedonawordorienteddevicethenumberofwordsisreturned = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // 
            uint thestringofbytesread = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // 
            uint standardErrorCodeSeeappendixA = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // 

            // TODO: Implement B8INB logic
            // Reads 8 bytes from a device. The input is fast, but the monitor call does not apply the defined echo

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 23B [B8INB / In8BytesFast]: deviceNo={logicaldevicenumberSeeappendixB} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(19, "B8INB", argCount, argAddresses);
        }
    }
}

#endif
