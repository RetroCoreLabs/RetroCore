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
        /// Default block size - can be changed by MON 076B SETBS
        /// </summary>
        private const uint DefaultBlockSize = 512;

        /// <summary>
        /// Maximum read size for single operation
        /// </summary>
        private const uint MaxReadSize = 65536;

        /// <summary>
        /// RFILE
        /// Code 117 (octal) = 79 decimal
        /// </summary>
        ///
        /// Function:
        /// Reads any number of bytes from a file. The read operation must start
        /// at the beginning of a block. The file must be opened for random read access.
        ///
        /// - The standard block size is 512 bytes. You can change this with SetBlockSize.
        /// - The first block is number 0.
        /// - Peripheral files are always read sequentially.
        ///
        /// Input Parameters:
        ///   FileNo - File number (64-127 for mass storage)
        ///   WaitFlag - Wait flag (0=return immediately if busy)
        ///   Buff - Buffer address to store data (output)
        ///   BlockNo - Block number (0-based)
        ///   NoOfBytes - Number of bytes to read
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1:
        ///     3   = End of file (line 26098)
        ///     86  = Not open for random read (line 26194)
        ///     87  = File number out of range (line 26195)
        ///     90  = No file opened with this number (line 26198)
        ///     97  = Transfer error (line 26218)
        ///     111 = Missing parameter (line 26232)
        ///     124 = Illegal parameter (line 26245)
        internal MonitorCallResult RFILE(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 5 || argCount < 5)
            {
                Logger.Log($"MON 117B [RFILE / ReadFromFile]: argCount={argCount} -> Error: Missing parameters (need 5)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint fileNo = ReadMemory32(argAddresses[0]);
            uint waitFlag = ReadMemory32(argAddresses[1]);
            uint bufferAddr = argAddresses[2];  // Output buffer address (not dereferenced)
            uint blockNo = ReadMemory32(argAddresses[3]);
            uint numBytes = ReadMemory32(argAddresses[4]);

            Logger.Log($"MON 117B [RFILE / ReadFromFile]: FileNo={fileNo}, WaitFlag={waitFlag}, BuffAddr=0x{bufferAddr:X8}, BlockNo={blockNo}, NoOfBytes={numBytes}", Logger.LogLevel.Debug);

            // Validate file number is in mass storage range (64-127)
            if (!DeviceClassification.IsMassStorageFile(fileNo))
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: Invalid file number (must be 64-127)", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Look up file in open file table
            var entry = _openFileTable.Get((int)fileNo);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: File not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                // (The file number does not correspond to any currently open file.)
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // A file CONNECTED AS A SEGMENT must not be read block-wise. The SINTRAN manual is
            // explicit - "You may not use ReadFromFile on a file which is connected as a segment" -
            // and the reason is that a connected file is MAPPED: its live contents are the pages in
            // the segment, which may not have been written back yet. Reading the host file behind
            // the mapping returns stale bytes and looks like data corruption in the caller.
            // (mon_117B_ReadFromFile.c:79-86.)
            if (entry.MappedAsSegment)
            {
                Logger.Log($"MON 117B [RFILE]: File {fileNo} is mapped as segment {entry.MappedSegmentNo} - use segment access", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174).
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check access mode allows random reading.
            // Valid modes per C reference (mon_117B_ReadFromFile.c:89-98): every RANDOM
            // access mode - ACCESS_RAND_RDWR(2), ACCESS_RAND_READ(3), ACCESS_RAND_RDWR_CTG(6),
            // ACCESS_RAND_READ_CTG(7), ACCESS_RAND_RDWR_RT(8), ACCESS_RAND_EXTEND(9).
            // Sequential modes (0,1,4,5) are NOT valid for RFILE.
            if (entry.AccessMode != FileAccessMode.RandomReadWrite &&
                entry.AccessMode != FileAccessMode.RandomRead &&
                entry.AccessMode != FileAccessMode.RandomReadWriteCommon &&
                entry.AccessMode != FileAccessMode.RandomReadCommon &&
                entry.AccessMode != FileAccessMode.RandomReadWriteContiguous &&
                entry.AccessMode != FileAccessMode.RandomReadWriteAppend)
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: File not open for random read (mode={entry.AccessMode})", Logger.LogLevel.Warning);
                // Decimal 86 = "Not open for random read" (octal 126). Monitor Calls.md Appendix A, line 26194.
                _regs.I1 = 86;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            if (entry.HostFile == null)
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: No host file handle", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Validate read size
            if (numBytes == 0)
            {
                // Nothing to read - success
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Read 0 bytes (nothing to do)", Logger.LogLevel.Debug);
                return new MonitorCallResult(success: true, kFlag: false);
            }

            if (numBytes > MaxReadSize)
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: Read size {numBytes} exceeds max {MaxReadSize}", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Calculate file offset from block number and seek to it.
            //
            // BlockNo is a SIGNED halfword. -1 means "read the NEXT block", i.e. resume
            // where the previous transfer stopped WITHOUT seeking to an absolute block.
            // Callers sign-extend it to a word (PLANC emits "H WCONV"), so -1 arrives here
            // as 0xFFFFFFFF. The old code read BlockNo as unsigned and computed
            // blockNo * blockSize, so -1 became 0xFFFFFFFF * 512 - a seek ~2.2 TB past EOF
            // that made every sequential read fail. Read it SIGNED before any multiply.
            // Mirrors the C reference mon_117B_ReadFromFile.c (block_no_signed handling).
            uint blockSize = entry.BlockSize > 0 ? entry.BlockSize : DefaultBlockSize;
            int blockNoSigned = (int)blockNo;

            try
            {
                if (blockNoSigned == -1)
                {
                    // Next block: resume at the recorded position (no absolute seek).
                    entry.HostFile.Seek(entry.CurrentPosition, System.IO.SeekOrigin.Begin);
                }
                else if (blockNoSigned < 0)
                {
                    // Only -1 is a legal negative block number.
                    Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: Illegal negative block number {blockNoSigned}", Logger.LogLevel.Warning);
                    // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                    _regs.I1 = 124;
                    return new MonitorCallResult(success: false, kFlag: true);
                }
                else
                {
                    // Absolute block: seek to block_no * block_size. 64-bit math avoids
                    // overflow for large (but legal) block numbers.
                    long fileOffset = (long)blockNo * blockSize;
                    entry.HostFile.Seek(fileOffset, System.IO.SeekOrigin.Begin);
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: Seek to block {blockNoSigned} failed: {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 97 = "Transfer error" (octal 141), the closest generic match for an
                // unexpected host I/O failure (no dedicated "seek error" entry exists in Appendix A).
                // Monitor Calls.md Appendix A, line 26218.
                _regs.I1 = 97;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read from file
            byte[] buffer = new byte[numBytes];
            int bytesRead;
            try
            {
                bytesRead = entry.HostFile.Read(buffer, 0, (int)numBytes);
            }
            catch (Exception ex)
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo} -> Error: Read failed: {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 97 = "Transfer error" (octal 141), the closest generic match for an
                // unexpected host I/O failure. Monitor Calls.md Appendix A, line 26218.
                _regs.I1 = 97;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Write data to emulator memory
            for (int i = 0; i < bytesRead; i++)
            {
                WriteMemory8(bufferAddr + (uint)i, buffer[i]);
            }

            // Update file position
            entry.CurrentPosition = (uint)entry.HostFile.Position;

            // RETURN CONTRACT per the carved SINTRAN L07 RFILE (006-S3FS worker 102130B),
            // corrected 2026-07-14 to align with nd500x mon_117B_ReadFromFile.c:
            //  - Error 3 (End-Of-File) is a RANGE check raised ONLY when the requested
            //    block/position is ENTIRELY beyond the file's data (carve bounds test
            //    102364-102402, SAA 3 @102403), i.e. bytesRead == 0. A block that exists
            //    but holds fewer bytes than requested PASSES and does the read.
            //  - A within-bounds read - even a short FINAL block that drained the file -
            //    returns SUCCESS (K clear) and writes the ACTUAL transferred byte count
            //    back to the caller in the NoOfBytes parameter (carve success path
            //    102433-102470: recompute count -> stored). That count is how the reader
            //    learns the length; it is NOT signalled by an error.
            // The previous handler returned error 3 on EVERY short read, so NC reading 4096
            // bytes of a 23-byte source saw K-set/EXIT-ERROR, treated the source as
            // unreadable, and rejected valid declarations. Fixing this is what lets NC
            // compile C functions. (Decimal 3 = "End of file", octal 003, Appendix A line 26098.)
            if (bytesRead == 0)
            {
                // Nothing available at the requested position -> genuinely at/past EOF.
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo}, Block={blockNo} -> EOF: requested {numBytes} bytes, got 0 (code 3)", Logger.LogLevel.Debug);
                _regs.I1 = 3;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Success (full or short read): report the ACTUAL bytes transferred back to the
            // caller in the NoOfBytes parameter (arg 4), matching the carve's count-write-back,
            // so the reader knows exactly how many bytes it got.
            WriteMemory32(argAddresses[4], (uint)bytesRead);
            if (bytesRead < numBytes)
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo}, Block={blockNo} -> Short read: requested {numBytes}, got {bytesRead} (SUCCESS, count returned), pos={entry.CurrentPosition}", Logger.LogLevel.Debug);
            }
            else
            {
                Logger.Log($"MON 117B [RFILE]: FileNo={fileNo}, Block={blockNo} -> Read {bytesRead} bytes, pos={entry.CurrentPosition}", Logger.LogLevel.Machine);
            }
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
