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
        /// SETBS
        /// Code 76 (octal) = 62 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the block size of an opened file. Monitor calls which read randomly from, or write randomly to 
        ///
        /// Input Parameters:
        ///   fileNumber - File number. See OpenFile.
        ///   blockSize - Block size in bytes. Must be an even number. Factors of 2048 are most efficient.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        internal MonitorCallResult SETBS(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and addresses
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 76B [SETBS / SetBlockSize]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint fileNumber = ReadMemory32(argAddresses[0]);
            uint blockSize = ReadMemory32(argAddresses[1]);

            Logger.Log($"MON 76B [SETBS / SetBlockSize]: FileNo={fileNumber}, BlockSize={blockSize}", Logger.LogLevel.Debug);

            // Validate file number is in mass storage range (64-127)
            if (!DeviceClassification.IsMassStorageFile(fileNumber))
            {
                Logger.Log($"MON 76B [SETBS]: FileNo={fileNumber} -> Error: Invalid file number (must be 64-127)", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Get file entry
            var entry = _openFileTable.Get((int)fileNumber);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 76B [SETBS]: FileNo={fileNumber} -> Error: File not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Validate block size (1-65536)
            if (blockSize == 0 || blockSize > 65536)
            {
                Logger.Log($"MON 76B [SETBS]: BlockSize={blockSize} -> Error: Invalid block size (must be 1-65536)", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Set block size
            entry.BlockSize = blockSize;

            Logger.Log($"MON 76B [SETBS]: FileNo={fileNumber} block size set to {blockSize}", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
