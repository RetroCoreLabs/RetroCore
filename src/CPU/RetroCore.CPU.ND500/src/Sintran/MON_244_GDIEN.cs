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
        /// GDIEN
        /// Code 244 (octal) = 164 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about a directory. The directory entry is returned. Appendix C describes the file s
        ///
        /// Input Parameters:
        ///   dirIndex - The directory index. See GetDirUserIndexes.
        ///   remoteFlag - Use 0 for local computer, 1 for remote.
        ///   remoteSystemId - Remote system identification if remoteFlag is 1.
        ///
        /// Output Parameters:
        ///   dirEntry - 42-byte directory entry written to argAddresses[1].
        ///   spareTrackFlag - Spare-track allocation flag written to argAddresses[2].
        ///   K flag set on error, error code in W1
        internal MonitorCallResult GDIEN(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint dirIndex = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // The directory index.
            uint remoteFlag = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Remote flag. 0=local, 1=remote.
            uint remoteSystemId = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Remote system ID if remote.
                                                                                      // --- OUTPUT PARAMETERS ---
                                                                                      // dirEntry written to argAddresses[1] (42-byte buffer)
                                                                                      // spareTrackFlag written to argAddresses[2]

            Logger.Log($"MON 244B [GDIEN / GetDirectoryEntry]: dirIndex={dirIndex}, remoteFlag={remoteFlag}, remoteSystemId={remoteSystemId} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement GDIEN logic
            // Gets information about a directory. The directory entry is returned. Appendix C describes the file s

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(164, "GDIEN", argCount, argAddresses);
        }
    }
}

#endif
