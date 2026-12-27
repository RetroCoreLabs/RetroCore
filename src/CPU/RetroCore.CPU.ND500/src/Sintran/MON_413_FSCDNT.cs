//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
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
        /// FSCDNT (FileNotAsSegment)
        /// Code 413 (octal) = 267 decimal
        ///
        /// Disconnects a file as a segment in your domain. FileAsSegment allows files
        /// to be accessed as segments. This monitor call disconnects the file.
        ///
        /// - The file is not closed.
        /// - The file is automatically disconnected by CloseFile.
        ///
        /// Parameters:
        ///   [I] FileNumber (INTEGER): File number (64-127). MANDATORY.
        ///   [I] LogSegmentNumber (INTEGER): Logical segment number. OPTIONAL. If omitted,
        ///       disconnect whichever segment the file is mapped to; if supplied, it must
        ///       match the mapped segment or the call fails with the mapping left intact.
        ///
        /// Returns:
        ///   K flag set on error, error code in W1:
        ///     87  = File number out of range (line 26195)
        ///     90  = No file opened with this number (line 26198)
        ///     111 = Missing parameter (line 26232)
        ///     124 = Illegal parameter (line 26245)
        /// </summary>
        internal MonitorCallResult FSCDNT(uint argCount, uint[] argAddresses)
        {
            // Only FileNumber is mandatory. LogSegmentNumber is OPTIONAL per the spec
            // ("[I] LogSegmentNumber (INTEGER2): Segment number (optional parameter)").
            // The old code required exactly 2 args and errored on 1; both emulators had
            // this wrong. Mirrors the C reference mon_413B_FileNotAsSegment.c.
            if (argAddresses == null || argAddresses.Length < 1 || argCount < 1)
            {
                Logger.Log($"MON 413B [FSCDNT / FileNotAsSegment]: argCount={argCount} -> Error: Missing parameter (need at least FileNumber)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read parameters. LogSegmentNumber is only present when arg_count >= 2.
            uint fileNo = ReadMemory32(argAddresses[0]);
            bool haveSegmentNo = (argCount >= 2 && argAddresses.Length >= 2);
            uint logSegmentNo = haveSegmentNo ? ReadMemory32(argAddresses[1]) : 0;

            Logger.Log($"MON 413B [FSCDNT / FileNotAsSegment]: IN: FileNo={Convert.ToString(fileNo, 8)}o, LogSegmentNo={(haveSegmentNo ? Convert.ToString(logSegmentNo, 8) + "o" : "(omitted)")}", Logger.LogLevel.Debug);

            // Validate file number is in mass storage range (64-127 = 100-177 octal)
            if (!DeviceClassification.IsMassStorageFile(fileNo))
            {
                Logger.Log($"MON 413B [FSCDNT]: Invalid file number {Convert.ToString(fileNo, 8)}o (must be 100-177)", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check file is open
            OpenFileEntry entry = _openFileTable.Get((int)fileNo);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 413B [FSCDNT]: File {Convert.ToString(fileNo, 8)}o not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check if this file is actually mapped as a segment.
            if (!entry.MappedAsSegment)
            {
                Logger.Log($"MON 413B [FSCDNT]: File {Convert.ToString(fileNo, 8)}o not mapped as segment", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                // Disconnecting a file that is not connected as a segment is an illegal-parameter
                // condition. The C reference settles this (mon_413B_FileNotAsSegment.c:65-67 uses
                // MON_ERR_ILLEGAL_PARAMETER); earlier this was a TODO left at the invented 52.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // If (and only if) the caller SUPPLIED a LogSegmentNumber, it must match the
            // segment this file is actually connected to; a mismatch is an illegal parameter
            // value and the mapping MUST be left intact (do not disconnect). When the segment
            // number was omitted, disconnect whichever segment the file is mapped to.
            if (haveSegmentNo && entry.MappedSegmentNo != logSegmentNo)
            {
                Logger.Log($"MON 413B [FSCDNT]: File {Convert.ToString(fileNo, 8)}o mapped to segment {Convert.ToString(entry.MappedSegmentNo, 8)}o, not {Convert.ToString(logSegmentNo, 8)}o", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint disconnectedFrom = entry.MappedSegmentNo;

            // FLUSH THE MAPPING BACK TO THE FILE FIRST.
            //
            // A connected file is MAPPED, not copied: the program writes the FILE through ordinary
            // memory accesses to the segment. Tearing the mapping down without writing it back
            // throws away everything the program built - silently, because the call still reports
            // success. This used to do exactly that.
            //
            // MON 43B CLOSE already flushes, through OpenFileTable.Close's SegmentWriteBack hook.
            // An EXPLICIT disconnect has to do the same (mon_413B_FileNotAsSegment.c:89-101), and
            // it is the more dangerous of the two: the file stays open afterwards, so nothing later
            // comes along to save the data.
            //
            // Uses the same hook as CLOSE so there is one write-back path, not two that can drift.
            if (_openFileTable.SegmentWriteBack != null && !string.IsNullOrEmpty(entry.HostPath))
            {
                _openFileTable.SegmentWriteBack(disconnectedFrom, entry.HostPath);
            }

            // Clear segment mapping state. The file STAYS OPEN (CloseFile disconnects
            // automatically); this call only tears down the segment mapping.
            entry.MappedAsSegment = false;
            entry.MappedSegmentNo = 0;
            entry.SegmentAccessType = 0;

            Logger.Log($"MON 413B [FSCDNT]: OUT: File {Convert.ToString(fileNo, 8)}o disconnected from segment {Convert.ToString(disconnectedFrom, 8)}o", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
