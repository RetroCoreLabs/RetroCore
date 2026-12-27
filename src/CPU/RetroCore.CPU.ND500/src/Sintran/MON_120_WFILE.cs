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
        /// Maximum write size for single operation
        /// </summary>
        private const uint MaxWriteSize = 65536;

        /// <summary>
        /// WFILE
        /// Code 120 (octal) = 80 decimal
        /// </summary>
        ///
        /// Function:
        /// Writes any number of bytes to a file. The write operation must start
        /// at the beginning of a block. The file must be opened for random write access.
        ///
        /// - The standard block size is 512 bytes. You can change this with SetBlockSize.
        /// - The first block is number 0.
        /// - Peripheral files are always written sequentially.
        ///
        /// Input Parameters:
        ///   FileNo - File number (64-127 for mass storage)
        ///   ReturnFlag - Return flag (0=return immediately if busy)
        ///   Buff - Buffer address containing data to write (input)
        ///   BlockNo - Block number (0-based)
        ///   NoOfBytes - Number of bytes to write
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1:
        ///     85  = Not open for random write (line 26193)
        ///     87  = File number out of range (line 26195)
        ///     90  = No file opened with this number (line 26198)
        ///     97  = Transfer error (line 26218)
        ///     111 = Missing parameter (line 26232)
        ///     124 = Illegal parameter (line 26245)
        internal MonitorCallResult WFILE(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 5 || argCount < 5)
            {
                Logger.Log($"MON 120B [WFILE / WriteToFile]: argCount={argCount} -> Error: Missing parameters (need 5)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint fileNo = ReadMemory32(argAddresses[0]);
            uint returnFlag = ReadMemory32(argAddresses[1]);
            uint bufferAddr = argAddresses[2];  // Input buffer address (not dereferenced)
            uint blockNo = ReadMemory32(argAddresses[3]);
            uint numBytes = ReadMemory32(argAddresses[4]);

            Logger.Log($"MON 120B [WFILE / WriteToFile]: FileNo={fileNo}, ReturnFlag={returnFlag}, BuffAddr=0x{bufferAddr:X8}, BlockNo={blockNo}, NoOfBytes={numBytes}", Logger.LogLevel.Debug);

            // Validate file number is in mass storage range (64-127)
            if (!DeviceClassification.IsMassStorageFile(fileNo))
            {
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: Invalid file number (must be 64-127)", Logger.LogLevel.Warning);
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                _regs.I1 = 87;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Look up file in open file table
            var entry = _openFileTable.Get((int)fileNo);
            if (entry == null || !entry.InUse)
            {
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: File not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                // (The file number does not correspond to any currently open file.)
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // A file CONNECTED AS A SEGMENT must not be written block-wise. A connected file is
            // MAPPED: the program's writes live in the segment's pages until they are written back.
            // Writing the host file underneath the mapping puts two versions of the file in play,
            // and the next write-back silently discards whichever one WFILE just wrote.
            // (mon_120B_WriteToFile.c:81-86.)
            if (entry.MappedAsSegment)
            {
                Logger.Log($"MON 120B [WFILE]: File {fileNo} is mapped as segment {entry.MappedSegmentNo} - use segment access", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174).
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Check access mode allows random writing.
            // Valid modes per C reference (mon_120B_WriteToFile.c:89-95): the WRITABLE
            // random access modes only - ACCESS_RAND_RDWR(2), ACCESS_RAND_RDWR_CTG(6),
            // ACCESS_RAND_RDWR_RT(8), ACCESS_RAND_EXTEND(9). Read-only random modes
            // ACCESS_RAND_READ(3)/ACCESS_RAND_READ_CTG(7) and all sequential modes are
            // NOT valid for WFILE.
            if (entry.AccessMode != FileAccessMode.RandomReadWrite &&
                entry.AccessMode != FileAccessMode.RandomReadWriteCommon &&
                entry.AccessMode != FileAccessMode.RandomReadWriteContiguous &&
                entry.AccessMode != FileAccessMode.RandomReadWriteAppend)
            {
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: File not open for random write (mode={entry.AccessMode})", Logger.LogLevel.Warning);
                // Decimal 85 = "Not open for random write" (octal 125). Monitor Calls.md Appendix A, line 26193.
                _regs.I1 = 85;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            if (entry.HostFile == null)
            {
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: No host file handle", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Validate write size
            if (numBytes == 0)
            {
                // Nothing to write - success
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Write 0 bytes (nothing to do)", Logger.LogLevel.Debug);
                return new MonitorCallResult(success: true, kFlag: false);
            }

            if (numBytes > MaxWriteSize)
            {
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: Write size {numBytes} exceeds max {MaxWriteSize}", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Calculate file offset from block number and seek to it.
            //
            // BlockNo is a SIGNED halfword. -1 means "write the NEXT block", i.e. resume
            // where the previous transfer stopped WITHOUT seeking to an absolute block.
            // Callers sign-extend it to a word (PLANC emits "H WCONV"), so -1 arrives here
            // as 0xFFFFFFFF. The old code read BlockNo as unsigned and computed
            // blockNo * blockSize, so -1 became 0xFFFFFFFF * 512 - a seek ~2.2 TB past EOF
            // that made every sequential write fail. Read it SIGNED before any multiply.
            // Mirrors the C reference mon_120B_WriteToFile.c and RFILE (MON_117_RFILE.cs).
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
                    Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: Illegal negative block number {blockNoSigned}", Logger.LogLevel.Warning);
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
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: Seek to block {blockNoSigned} failed: {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 97 = "Transfer error" (octal 141), the closest generic match for an
                // unexpected host I/O failure (no dedicated "seek error" entry exists in Appendix A).
                // Monitor Calls.md Appendix A, line 26218.
                _regs.I1 = 97;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read data from emulator memory
            byte[] buffer = new byte[numBytes];
            for (uint i = 0; i < numBytes; i++)
            {
                buffer[i] = ReadMemory8(bufferAddr + i);
            }

            // Write to file
            try
            {
                entry.HostFile.Write(buffer, 0, (int)numBytes);
                entry.HostFile.Flush();
            }
            catch (Exception ex)
            {
                Logger.Log($"MON 120B [WFILE]: FileNo={fileNo} -> Error: Write failed: {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 97 = "Transfer error" (octal 141), the closest generic match for an
                // unexpected host I/O failure. Monitor Calls.md Appendix A, line 26218.
                _regs.I1 = 97;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Update file position
            entry.CurrentPosition = (uint)entry.HostFile.Position;

            // Raise this session's max byte pointer if the write extended the file
            OpenFileTable.NoteWrite(entry);

            Logger.Log($"MON 120B [WFILE]: FileNo={fileNo}, Block={blockNo} -> Wrote {numBytes} bytes, pos={entry.CurrentPosition}", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
