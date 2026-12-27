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
        /// SMAX
        /// Code 73 (octal) = 59 decimal
        /// </summary>
        ///
        /// Function:
        /// Sets the value of the maximum byte pointer in an opened file (i.e. the number of bytes minus 1). The
        ///
        /// Input Parameters:
        ///   filenumberSeeOpenFile - UNKNOWN
        ///   maximumfilesizeinbytes - UNKNOWN
        ///   standardErrorCodeSeeappendixA - UNKNOWN
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult SMAX(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and addresses
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 73B [SMAX / SetMaxBytes]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint fileNumber = ReadMemory32(argAddresses[0]);
            uint maxBytePointer = ReadMemory32(argAddresses[1]);

            Logger.Log($"MON 73B [SMAX / SetMaxBytes]: FileNo={fileNumber}, MaxBytePtr={maxBytePointer}", Logger.LogLevel.Debug);

            // Validate file number is in mass storage range (64-127)
            if (!DeviceClassification.IsMassStorageFile(fileNumber))
            {
                Logger.Log($"MON 73B [SMAX]: FileNo={fileNumber} -> Error: Invalid file number (must be 64-127)", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Get file entry
            var entry = _openFileTable.Get((int)fileNumber);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 73B [SMAX]: FileNo={fileNumber} -> Error: File not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check access mode allows writing.
            // UNRESOLVED (do not invent): this check blocks both SequentialRead and RandomRead,
            // i.e. "not open for write" without knowing whether sequential or random write was
            // wanted. Appendix A only has direction-specific entries - "Not open for sequential
            // write" (83, octal 123, line 26191) and "Not open for random write" (85, octal 125,
            // line 26193) - no generic "not open for write". Left as the pre-existing invented
            // code 52 ("Invalid parameter", which is itself wrong per Appendix A line 26245 =
            // "Illegal parameter" = 124, not 52) until this is resolved.
            // TODO(error-code): no Appendix A entry matches generic "not open for write"; currently
            // emits 52 which actually means nothing in Appendix A (52 decimal/064 octal = "No such friend").
            if (entry.AccessMode == FileAccessMode.SequentialRead || entry.AccessMode == FileAccessMode.RandomRead)
            {
                Logger.Log($"MON 73B [SMAX]: FileNo={fileNumber} -> Error: File not open for write", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                // A file open only for reading is an illegal parameter for SetMaxBytes (write op).
                // The C reference settles this (mon_73B SetMaxBytes.c:70-72 uses
                // MON_ERR_ILLEGAL_PARAMETER); earlier this was a TODO left at the invented 52.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Set max bytes (pointer + 1 = number of bytes).
            uint newSize = maxBytePointer + 1;

            // Per the carved SINTRAN L07 SMAX (aligned 2026-07-14 with nd500x
            // mon_73B_SetMaxBytes.c): SMAX only RECORDS the logical max-byte length; the
            // physical file length is applied at CLOSE (43B), NOT now. Immediately truncating
            // the host file here (the old HostFile.SetLength(newSize)) shortens a scratch file
            // under the program's feet, so a later read-back delivers a truncated image - which
            // is exactly what broke NC's scratch handling. Just record the logical length; do
            // NOT touch the host file.
            entry.ObjectEntry.BytesInFile = newSize;

            // Mark that a length was DECLARED, so CLOSE knows to truncate the host file to it.
            // Without this flag CLOSE cannot tell a real SMAX length from a stale or zero
            // BytesInFile, and the file keeps whatever block-aligned length the writes left.
            entry.MaxBytesSet = true;

            Logger.Log($"MON 73B [SMAX]: FileNo={fileNumber} max bytes set to {newSize} (logical only, applied at CLOSE)", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
