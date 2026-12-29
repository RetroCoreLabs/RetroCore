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
        /// MDLFI
        /// Code 54 (octal) = 44 decimal
        /// </summary>
        ///
        /// Function:
        /// Deletes a file. The pages of the file are released.
        ///
        /// - You must have directory access to the file in order to delete it.
        /// - RT programs can delete a file if user RT has directory access to it.
        /// - Include a version number in the file name to delete specific versions.
        ///
        /// Input Parameters:
        ///   FileName - File name to delete
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1:
        ///     46  = No such file name (Monitor Calls.md Appendix A, line 26154)
        ///     97  = Transfer error (line 26218)
        ///     111 = Missing parameter (line 26232)
        internal MonitorCallResult MDLFI(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and addresses
            if (argCount < 1 || argAddresses == null || argAddresses.Length < 1)
            {
                Logger.Log($"MON 54B [MDLFI / DeleteFile]: argCount={argCount} -> Error: Missing parameters (need 1)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            // Read filename string from memory as a STRING DESCRIPTOR {maxlen:4, ptr:4} - the same
            // encoding NC uses for the 50B OPEN filename and the 317B UECOM command (nc-a06 builds
            // a {0x80, &string} descriptor, e.g. 0x0802E159 `w1 := $0x80` before the call). Reading
            // the arg slot directly (the old ReadSintranString) picks up the descriptor's maxlen
            // word (high byte 0x00) and returns EMPTY, so a delete/rename NC drives through MDLFI
            // is silently dropped - this is the same descriptor-vs-raw bug we fixed on 317B UECOM.
            // ReadDescriptorString auto-detects and still handles a bare SINTRAN string. Aligned
            // 2026-07-14 with nd500x (OPEN uses the descriptor decoder; MDLFI must too).
            // Buffer SIZE, not character count: ReadDescriptorString keeps maxLength-1, so 64 gave 63
            // characters. The C sizes this buffer 65 for 64 usable characters. See MON_50_OPEN.cs.
            string filename = ReadDescriptorString(argAddresses[0], 65);

            Logger.Log($"MON 54B [MDLFI / DeleteFile]: FileName='{filename}'", Logger.LogLevel.Debug);

            // Validate filename
            if (string.IsNullOrEmpty(filename))
            {
                Logger.Log($"MON 54B [MDLFI]: Empty filename", Logger.LogLevel.Warning);
                // Decimal 46 = 56B "No such file name"
                // (ND-860228-2-EN SINTRAN III Monitor Calls, Appendix A error list).
                //
                // An empty name names no file, so "no such file name" is what happened. The C
                // reports the generic 174B (mon_54B_DeleteFile.c:46) and moves -
                // see DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Translate SINTRAN path to host path
            string hostPath;
            try
            {
                hostPath = SintranPath.TranslateToHost(filename, null, _openFileTable.BaseDirectory ?? ".", CurrentUser);
            }
            catch (ArgumentException ex)
            {
                Logger.Log($"MON 54B [MDLFI]: Invalid filename '{filename}': {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 46 = 56B "No such file name" - a name we cannot turn into a path names no
                // file we have. Same reasoning as the empty-name check above; the C reports 174B
                // and moves. See DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check if file exists
            if (!File.Exists(hostPath))
            {
                Logger.Log($"MON 54B [MDLFI]: File '{hostPath}' not found", Logger.LogLevel.Warning);
                _regs.I1 = 46;  // File not found
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Delete the file
            try
            {
                File.Delete(hostPath);
                Logger.Log($"MON 54B [MDLFI]: Deleted file '{hostPath}'", Logger.LogLevel.Machine);
            }
            catch (Exception ex)
            {
                Logger.Log($"MON 54B [MDLFI]: Failed to delete file '{hostPath}': {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 97 = 141B "Transfer error" - the name was good and the file was found, the
                // DELETE failed. Not an illegal parameter. The C reports 174B
                // (mon_54B_DeleteFile.c:66) and moves. See DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                _regs.I1 = 97;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
