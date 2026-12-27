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
        /// FSCNT (FileAsSegment)
        /// Code 412 (octal) = 266 decimal
        ///
        /// Connects a file as a segment to your domain. You can then access the file
        /// as a logical segment. This reduces the access time.
        ///
        /// - The file must be open.
        /// - The file is disconnected when it is closed.
        /// - A file may be connected to several processes simultaneously.
        /// - You may not use ReadFromFile (MON 117) or WriteToFile (MON 120) on a
        ///   file which is connected as a segment.
        ///
        /// Parameters:
        ///   [I] FileNo (INTEGER): File number (64-127)
        ///   [I] LogSegmentNo (INTEGER): Logical segment number to use (0=auto-select)
        ///   [I] AccessType (INTEGER): Access type (0=read, 1=write, 2=read/write)
        ///   [O] SegmentNo (INTEGER): Actual segment number assigned
        /// </summary>
        /// <returns>
        /// K flag set on error, error code in W1:
        ///   87  = File number out of range (line 26195)
        ///   90  = No file opened with this number (line 26198)
        ///   111 = Missing parameter (line 26232)
        ///   124 = Illegal parameter (line 26245)
        /// </returns>
        internal MonitorCallResult FSCNT(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 3 || argCount < 3)
            {
                Logger.Log($"MON 412B [FSCNT / FileAsSegment]: argCount={argCount} -> Error: Missing parameters (need 3)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read parameters
            uint fileNo = ReadMemory32(argAddresses[0]);
            uint logSegmentNo = ReadMemory32(argAddresses[1]);
            uint accessType = ReadMemory32(argAddresses[2]);

            Logger.Log($"MON 412B [FSCNT / FileAsSegment]: IN: FileNo={Convert.ToString(fileNo, 8)}o, LogSegmentNo={Convert.ToString(logSegmentNo, 8)}o, AccessType={Convert.ToString(accessType, 8)}o", Logger.LogLevel.Debug);

            // Validate file number is in mass storage range (64-127 = 100-177 octal)
            if (!DeviceClassification.IsMassStorageFile(fileNo))
            {
                Logger.Log($"MON 412B [FSCNT]: Invalid file number {Convert.ToString(fileNo, 8)}o (must be 100-177)", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Validate access type
            if (accessType > 3)
            {
                Logger.Log($"MON 412B [FSCNT]: Invalid access type {Convert.ToString(accessType, 8)}o (must be 0-3)", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check file is open
            OpenFileEntry entry = _openFileTable.Get((int)fileNo);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 412B [FSCNT]: File {Convert.ToString(fileNo, 8)}o not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check if already mapped
            // UNRESOLVED (do not invent): Appendix A has no entry for "file already connected
            // as segment". Left as the pre-existing invented code 52, which is itself wrong per
            // Appendix A (52 decimal/064 octal = "No such friend", unrelated).
            // TODO(error-code): no Appendix A entry matches "file already mapped to segment";
            // currently emits 52 which actually means "No such friend".
            if (entry.MappedAsSegment)
            {
                Logger.Log($"MON 412B [FSCNT]: File {Convert.ToString(fileNo, 8)}o already mapped to segment {Convert.ToString(entry.MappedSegmentNo, 8)}o", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                // Connecting a file that is already connected as a segment is an illegal-parameter
                // condition. The C reference settles this (mon_412B_FileAsSegment.c:71-74 uses
                // MON_ERR_ILLEGAL_PARAMETER); earlier this was a TODO left at the invented 52.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Build the real backing store: a PS_ADI (two-level) demand-grown segment whose pages
            // are allocated as the program touches them, with the file's current contents loaded
            // in. Without this the connection is bookkeeping only and nothing can ever be written
            // back. AccessType 1 is "uninitialized empty file", so its pages are left zeroed.
            //
            // WRITABILITY COMES FROM THE FILE'S OPEN MODE, NOT FROM AccessType.
            //
            // AccessType is a HINT about the file's CONTENT and expected use, not a permission:
            //   0 = file contains initial data      1 = uninitialized empty file
            //   2 = primarily sequential access     3 = combination of 1 and 2
            // (mon_registry.c 412B parameter text, and mon_412B_FileAsSegment.c:16.)
            //
            // Reading a permission out of it was wrong in two directions: type 3 ("uninitialized +
            // sequential") was mapped to read-only, and type 0 ("has initial data") likewise - so a
            // file opened for read/write got a read-only segment. LED connects scratch file 64 with
            // AccessType 3, then writes to it, and every write trapped 44B "Protect violation" in a
            // loop it could not escape.
            //
            // The C reference derives it from the open mode instead
            // (mon_412B_FileAsSegment.c:91-95): read-only ONLY for the three read-only open modes.
            bool writable = OpenFileTable.AllowsWrite(entry.AccessMode);
            bool connected = _cpu.ConnectFileAsSegment(
                (byte)_regs.CED, logSegmentNo, accessType, writable, entry.HostPath, out uint assignedSegment);

            if (!connected)
            {
                Logger.Log($"MON 412B [FSCNT]: could not build a backing segment for file {Convert.ToString(fileNo, 8)}o", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174).
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Mark file as mapped to the segment it ACTUALLY got, not the one asked for. With
            // LogSegmentNo=0 (first free) those differ, and a later 413B FSCDNT looks the file
            // up by this number - recording the request would disconnect the wrong segment.
            entry.MappedAsSegment = true;
            entry.MappedSegmentNo = assignedSegment;
            entry.SegmentAccessType = (byte)accessType;

            // Hand the ASSIGNED number back through the caller's output parameter. This is how a
            // caller learns which segment its file landed on, and therefore which address to read
            // it at. Writing the INPUT back instead is what broke the C compile: NC-A06 asks for
            // 0 (first free), got 0 back, and built a null segment base from it.
            if (argCount >= 4 && argAddresses.Length >= 4)
            {
                WriteMemory32(argAddresses[3], assignedSegment);
            }

            // Also leave it in W1 - some callers read the result register rather than the output
            // parameter. Mirrors the C reference (mon_412B_FileAsSegment.c set_error_code).
            _regs.I1 = assignedSegment;

            Logger.Log($"MON 412B [FSCNT]: OUT: File {Convert.ToString(fileNo, 8)}o connected as segment {Convert.ToString(assignedSegment, 8)}o (requested={Convert.ToString(logSegmentNo, 8)}o, access={Convert.ToString(accessType, 8)}o)", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
