//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.IO;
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
        /// SINTRAN page size in bytes
        /// </summary>
        private const uint SintranPageSize = 2048;

        /// <summary>
        /// CRALF
        /// Code 221 (octal) = 145 decimal
        /// </summary>
        ///
        /// Function:
        /// Creates a file. The file may be indexed, contiguous, or allocated.
        /// Most files are indexed. The size of indexed files expands automatically
        /// when written to.
        ///
        /// - You need directory access to the user who owns the file.
        /// - An indexed file not yet written to may be converted to a contiguous file.
        ///
        /// Input Parameters:
        ///   FileName - File name (including optional type after colon)
        ///   StartAddress - Start address (for contiguous files), 0 for indexed
        ///   NoOfPages - Initial size in pages (1 page = 2048 bytes), 0 for indexed
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1:
        ///     46  = No such file name (Monitor Calls.md Appendix A, line 26154)
        ///     62  = File already exists (line 26170)
        ///     97  = Transfer error (line 26218)
        ///     111 = Missing parameter (line 26232)
        internal MonitorCallResult CRALF(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 1 || argCount < 1)
            {
                Logger.Log($"MON 221B [CRALF / CreateFile]: argCount={argCount} -> Error: Missing parameters (need at least 1)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            // Read filename string from memory (handles FORTRAN descriptors and SINTRAN strings)
            // Buffer SIZE, not character count: ReadDescriptorString keeps maxLength-1, so 64 gave 63
            // characters. The C sizes this buffer 65 for 64 usable characters. See MON_50_OPEN.cs.
            string filename = ReadDescriptorString(argAddresses[0], 65);

            // Optional parameters
            uint startAddress = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0;
            uint numPages = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 1;

            Logger.Log($"MON 221B [CRALF / CreateFile]: FileName='{filename}', StartAddr={startAddress}, NoOfPages={numPages}", Logger.LogLevel.Debug);

            // Validate filename
            if (string.IsNullOrEmpty(filename))
            {
                Logger.Log($"MON 221B [CRALF]: Empty filename", Logger.LogLevel.Warning);
                // Decimal 46 = 56B "No such file name"
                // (ND-860228-2-EN SINTRAN III Monitor Calls, Appendix A error list).
                //
                // A name we cannot use names no file. The C reports the generic 174B
                // (mon_221B_CreateFile.c:57) and moves - see DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Translate SINTRAN path to host path
            string hostPath;
            try
            {
                hostPath = SintranPath.TranslateToHost(filename, "DATA", _openFileTable.BaseDirectory ?? ".", CurrentUser);
            }
            catch (ArgumentException ex)
            {
                Logger.Log($"MON 221B [CRALF]: Invalid filename '{filename}': {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 46 = 56B "No such file name"
                // (ND-860228-2-EN SINTRAN III Monitor Calls, Appendix A error list).
                //
                // A name we cannot use names no file. The C reports the generic 174B
                // (mon_221B_CreateFile.c:57) and moves - see DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check if file already exists
            if (File.Exists(hostPath))
            {
                Logger.Log($"MON 221B [CRALF]: File '{hostPath}' already exists", Logger.LogLevel.Warning);
                // Decimal 62 = "File already exists" (octal 076). Monitor Calls.md Appendix A, line 26170.
                // (The invented value 58 previously used here is "Space already allocated" in
                // Appendix A - unrelated to this condition.)
                _regs.I1 = 62;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Ensure parent directory exists
            SintranPath.EnsureParentDirectory(hostPath);

            // Create empty file
            FileStream fs = null;
            try
            {
                fs = new FileStream(hostPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);

                // If numPages > 0, pre-allocate space (1 page = 2048 bytes)
                if (numPages > 0)
                {
                    uint initialSize = numPages * SintranPageSize;
                    fs.SetLength(initialSize);
                }

                fs.Close();
                fs = null;

                Logger.Log($"MON 221B [CRALF]: Created file '{hostPath}' ({numPages} pages)", Logger.LogLevel.Machine);
            }
            catch (Exception ex)
            {
                Logger.Log($"MON 221B [CRALF]: Failed to create file '{hostPath}': {ex.Message}", Logger.LogLevel.Warning);
                fs?.Close();
                // Decimal 97 = 141B "Transfer error" - the name was good, the CREATE failed. Not an
                // illegal parameter. The C reports 174B (mon_221B_CreateFile.c:98) and moves.
                // See DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                _regs.I1 = 97;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
