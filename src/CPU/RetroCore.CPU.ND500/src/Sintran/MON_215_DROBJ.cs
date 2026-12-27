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
        /// DROBJ
        /// Code 215 (octal) = 141 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about a file. An object entry describes each file. It contains the file name, the a
        ///
        /// Input Parameters:
        ///   dirIndex - The directory index. See GetAllFileIndexes.
        ///   userIndex - The user index. See GetAllFileIndexes.
        ///   objectIndex - The object index. See GetAllFileIndexes.
        ///   remoteFlag - Use 0 for local computer, 1 for remote.
        ///   remoteSystemId - Remote system identification if remoteFlag is 1.
        ///
        /// Output Parameters:
        ///   buffer - 64 byte object entry written to argAddresses[0].
        ///   K flag set on error, error code in W1
        internal MonitorCallResult DROBJ(uint argCount, uint[] argAddresses)
        {
            // --- OUTPUT PARAMETERS ---
            uint buffer = (argCount > 0) ? argAddresses[0] : 0; // Buffer address for 64 byte object entry.
                                                                // --- INPUT PARAMETERS ---
            uint dirIndex = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The directory index.
            uint userIndex = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // The user index.
            uint objectIndex = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // The object index.
            uint remoteFlag = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Remote flag. 0=local, 1=remote.
            uint remoteSystemId = (argCount > 5) ? ReadMemory32(argAddresses[5]) : 0; // Remote system ID if remoteFlag is 1.

            // TODO: Implement DROBJ logic
            // Gets information about a file. An object entry describes each file. It contains the file name, the a

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 215B [DROBJ / Get file object entry]: dirIdx={dirIndex}, userIdx={userIndex}, objIdx={objectIndex}, remote={remoteFlag} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(141, "DROBJ", argCount, argAddresses);
        }
    }
}

#endif
