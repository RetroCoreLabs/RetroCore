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
        /// SETBT
        /// Code 74 (octal) = 60 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the next byte to be read or written in an opened mass-storage file.
        ///
        /// Input Parameters:
        ///   fileNumber - File number. See OpenFile.
        ///   bytePointer - Start byte in the file, i.e. number of next byte to be read or written.
        ///   errCode - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        /// <remarks>
        /// Ported from nd500x ndmonlib mon_74B_SetStartByte.c: sets the sequential read/write
        /// position to the given byte (the first byte is 0), recording it in the open-file entry
        /// and seeking the host file when one is attached.
        /// </remarks>
        internal MonitorCallResult SETBT(uint argCount, uint[] argAddresses)
        {
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 74B [SETBT / SetStartByte]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint fileNumber = ReadMemory32(argAddresses[0]); // File number. See OpenFile.
            uint bytePointer = ReadMemory32(argAddresses[1]); // Number of the next byte to be read or written.

            if (!DeviceClassification.IsMassStorageFile(fileNumber))
            {
                Logger.Log($"MON 74B [SETBT]: Invalid file number {System.Convert.ToString(fileNumber, 8)}B", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127).
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            var entry = _openFileTable.Get((int)fileNumber);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 74B [SETBT]: File {System.Convert.ToString(fileNumber, 8)}B not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132).
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            entry.CurrentPosition = bytePointer;
            if (entry.HostFile != null)
            {
                try
                {
                    entry.HostFile.Seek(bytePointer, System.IO.SeekOrigin.Begin);
                }
                catch (System.IO.IOException ex)
                {
                    Logger.Log($"MON 74B [SETBT]: Seek to byte {bytePointer} failed on file {System.Convert.ToString(fileNumber, 8)}B: {ex.Message}", Logger.LogLevel.Warning);
                    // Decimal 99 = "No such block" (octal 143) - the C side's MON_ERR_NO_SUCH_BLOCK.
                    _regs.I1 = 99;
                    return new MonitorCallResult(success: false, kFlag: true);
                }
            }

            Logger.Log($"MON 74B [SETBT / SetStartByte]: File {System.Convert.ToString(fileNumber, 8)}B byte pointer set to {bytePointer}", Logger.LogLevel.Debug);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
