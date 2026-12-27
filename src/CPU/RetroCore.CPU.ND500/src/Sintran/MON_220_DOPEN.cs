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
        /// DOPEN
        /// Code 220 (octal) = 144 decimal
        /// </summary>
        ///
        /// Function:
        /// Opens a file. Files must be opened before they can be accessed. For public users this monitor call i
        ///
        /// Input Parameters:
        ///   param1 - File number.
        ///   param2 - Access code. The legal values are shown below.
        ///   param2 - Sequential write.
        ///   param3 - Sequential read.
        ///   param4 - Random read or write.
        ///   param5 - Random read only.
        ///   param6 - Sequential read or write.
        ///   param7 - Sequential write append.
        ///   param8 - Random read or write common on contiguous files.
        ///   param9 - Random read common on contiguous files.
        ///   param10 - Random read or write on contiguous files. Direct transfer for ReadFromFile, Writ
        ///   param11 - Random read, write append for WriteToFile.
        ///   param13 - File name.
        ///   param14 - File type. Do not include the colon. Default is 'SYMB'.
        ///   param15 - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult DOPEN(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint fileNumber = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // File number.
            uint accessCode = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Access code. The legal values are shown below.
            uint seqWrite = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Sequential write.
            uint param3 = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Sequential read.
            uint param4 = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Random read or write.
            uint param5 = (argCount > 5) ? ReadMemory32(argAddresses[5]) : 0; // Random read only.
            uint param6 = (argCount > 6) ? ReadMemory32(argAddresses[6]) : 0; // Sequential read or write.
            uint param7 = (argCount > 7) ? ReadMemory32(argAddresses[7]) : 0; // Sequential write append.
            uint param8 = (argCount > 8) ? ReadMemory32(argAddresses[8]) : 0; // Random read or write common on contiguous files.
            uint param9 = (argCount > 9) ? ReadMemory32(argAddresses[9]) : 0; // Random read common on contiguous files.
            uint param10 = (argCount > 10) ? ReadMemory32(argAddresses[10]) : 0; // Random read or write on contiguous files. Direct transfer for ReadFromFile, Writ
            uint param11 = (argCount > 11) ? ReadMemory32(argAddresses[11]) : 0; // Random read, write append for WriteToFile.
            uint param13 = (argCount > 12) ? ReadMemory32(argAddresses[12]) : 0; // File name.
            uint param14 = (argCount > 13) ? ReadMemory32(argAddresses[13]) : 0; // File type. Do not include the colon. Default is 'SYMB'.
            uint param15 = (argCount > 14) ? ReadMemory32(argAddresses[14]) : 0; // Standard Error Code. See appendix A.

            // TODO: Implement DOPEN logic
            // Opens a file. Files must be opened before they can be accessed. For public users this monitor call i

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 220B [DOPEN / Open file]: fileNum={fileNumber}, accessCode={accessCode} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(144, "DOPEN", argCount, argAddresses);
        }
    }
}

#endif
