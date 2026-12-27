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
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// CLOSE - Close one or more files.
        /// Code 43B (octal) = 35 decimal
        ///
        /// Closes one or more files. Files must be opened before they are
        /// accessed. Afterwards they should be closed.
        ///
        /// Parameters (from MASTER reference ND-860228.2 EN):
        ///   [I] FileNumber (INTEGER) - File number returned when file was opened.
        ///       -1 = close all files not permanently open
        ///       -2 = close all files including scratch and permanently open files
        ///
        /// Returns:
        ///   K flag set on error, error code in W1:
        ///     87  = File number out of range (line 26195)
        ///     90  = No file opened with this number (line 26198)
        ///     111 = Missing parameter (line 26232)
        /// </summary>
        internal MonitorCallResult CLOSE(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count
            if (argCount < 1 || argAddresses == null || argAddresses.Length < 1)
            {
                Logger.Log($"MON 43B [CLOSE / CloseFile]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read file number as SIGNED - negative values have special meaning
            int fileNumber = (int)ReadMemory32(argAddresses[0]);

            Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo={fileNumber}", Logger.LogLevel.Debug);

            // Handle special case: -1 means close all files not permanently open
            // NOTE: unlike the C reference, C#'s OpenFileTable.Reset() already calls Close() on
            // every in-use entry (which flushes and closes the host FileStream), so the -1/-2 bulk
            // paths below do NOT have the silent-data-loss bug that made nd500x switch these to
            // close_all_for_exit. Reset here also clears the nesting generation, which is what a
            // bulk close means. Do not "fix" this by swapping in CloseAllForExit: that would skip
            // the caller's files whenever a nested program issued the bulk close.
            if (fileNumber == -1)
            {
                Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo=-1 -> Closed all files", Logger.LogLevel.Machine);
                _openFileTable.Reset();
                return new MonitorCallResult(success: true, kFlag: false);
            }

            // Handle special case: -2 means close all including scratch and permanently open
            if (fileNumber == -2)
            {
                Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo=-2 -> Closed all files including scratch", Logger.LogLevel.Machine);
                _openFileTable.Reset();
                return new MonitorCallResult(success: true, kFlag: false);
            }

            // Validate file number is in mass storage range
            if (fileNumber < 0 || !DeviceClassification.IsMassStorageFile((uint)fileNumber))
            {
                Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo={fileNumber} -> Error: Invalid file number", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Close the file
            int result = _openFileTable.Close(fileNumber);
            if (result < 0)
            {
                // Map error code. OpenFileTable.Close() returns the true SINTRAN decimal
                // error code, negated, as its sentinel value.
                uint errorCode;
                switch (result)
                {
                    case -87: errorCode = 87; break;  // File number out of range (line 26195)
                    case -90: errorCode = 90; break;  // No file opened with this number (line 26198)
                    default: errorCode = 124; break;  // Illegal parameter (octal 174, line 26245) - unmapped sentinel
                }

                Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo={fileNumber} -> Error: {errorCode}", Logger.LogLevel.Warning);
                _regs.I1 = errorCode;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo={fileNumber} -> Closed", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
