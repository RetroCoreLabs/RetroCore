//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.CPU.ND500.Sintran.FileSystem;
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
        /// RMAX
        /// Code 62 (octal) = 50 decimal
        /// </summary>
        ///
        /// Function:
        /// Get the number of bytes in a file. Returns the maximum byte address + 1.
        ///
        /// Monitor call format:
        ///   MON 62
        ///
        /// Input Parameters:
        ///   T = logical device number (ND-100)
        ///   For ND-500: File handle in parameter
        ///
        /// Output Parameters:
        ///   Error return: A = error number, K=1
        ///   Skip return: AD = maximum number of bytes in file, K=0
        ///
        /// Rules:
        /// 1. Callable from background, foreground, and FORTRAN.
        /// 2. The file must be opened before RMAX can be used.
        /// 3. The result is the number of bytes allocated for the file.
        internal MonitorCallResult RMAX(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and addresses
            if (argCount < 1 || argAddresses == null || argAddresses.Length < 1)
            {
                Logger.Log($"MON 62B [RMAX / GetBytesInFile]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint fileNumber = ReadMemory32(argAddresses[0]);

            Logger.Log($"MON 62B [RMAX / GetBytesInFile]: FileNo={fileNumber}", Logger.LogLevel.Debug);

            // Validate file number is in mass storage range (64-127)
            if (!DeviceClassification.IsMassStorageFile(fileNumber))
            {
                Logger.Log($"MON 62B [RMAX]: FileNo={fileNumber} -> Error: Invalid file number (must be 64-127)", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Get file entry
            var entry = _openFileTable.Get((int)fileNumber);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 62B [RMAX]: FileNo={fileNumber} -> Error: File not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Get file size from host file
            uint bytesInFile = 0;
            if (entry.HostFile != null)
            {
                bytesInFile = (uint)entry.HostFile.Length;
            }

            Logger.Log($"MON 62B [RMAX]: FileNo={fileNumber} has {bytesInFile} bytes", Logger.LogLevel.Machine);

            // Write bytes to output parameter (arg[1])
            if (argCount >= 2)
            {
                WriteMemory32(argAddresses[1], bytesInFile);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
