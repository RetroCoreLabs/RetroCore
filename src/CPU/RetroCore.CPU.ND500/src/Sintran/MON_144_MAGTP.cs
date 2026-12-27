//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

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
        /// MAGTP
        /// Code 144 (octal) = 100 decimal
        /// </summary>
        ///
        /// Function:
        /// Performs various operations on floppy disks, magnetic tapes, Versatec plotters, and SCSI streamers.
        ///
        /// Input Parameters:
        ///   functionCode - Function code. See the following pages.
        ///   buffer - Buffer used for data transfer to and from the device.
        ///   deviceNo - Logical device number (or open-file number). See appendix B.
        ///   deviceParam1 - First device dependent parameter. See the following pages.
        ///   deviceParam2 - Second device dependent parameter. See the following pages.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in W1
        /// FUNCTION CODES - primary source: ND-60.050.06 SINTRAN III Users Guide, Table 9.1,
        /// page 232. Codes are OCTAL:
        ///
        ///   0   Read-Record        param1 = octal addr of data buffer (area users only)
        ///                          param2 = octal no. of words
        ///   1   Write-Record       (as above)
        ///   5   Unlock-and-Stop    6  Lock-Cassette      7   Erase-EOF
        ///   10  Advance-to-EOF     11 Reverse-to-EOF     12  Write-EOF
        ///   13  Rewind             14 Write-Erase-Gap    15  Back-Space-Records
        ///   16  Advance-Records    17 Unload
        ///   20  Read Status        21 Clear Device       23  Select Density-and-Parity
        ///   24  Read Last Status
        ///
        /// <remarks>
        /// <para>
        /// Corroboration that this is the right table: the ND linker's own wrapper at 0xB004E98A
        /// special-cases function codes 0x10 and 0x14 (16 and 20 decimal = 20B and 24B octal) =
        /// exactly Read Status / Read Last Status, the codes the manual says take dummy parameters.
        /// The table's numbering skips 8 and 9, confirming it is octal.
        /// </para>
        /// <para>Ported from nd500x ndmonlib mon_144B_DeviceFunction.c.</para>
        /// </remarks>
        internal MonitorCallResult MAGTP(uint argCount, uint[] argAddresses)
        {
            if (argCount < 5 || argAddresses == null || argAddresses.Length < 5)
            {
                Logger.Log($"MON 144B [MAGTP / DeviceFunction]: Missing parameters (need 5, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint functionCode = ReadMemory32(argAddresses[0]); // Function code.
            uint bufferAddr = argAddresses[1];                 // Buffer address for data transfer.
            uint deviceNo = ReadMemory32(argAddresses[2]);     // Logical device number (or open-file number).
            uint deviceParam1 = ReadMemory32(argAddresses[3]); // First device dependent parameter.
            uint deviceParam2 = ReadMemory32(argAddresses[4]); // Second device dependent parameter.

            Logger.Log($"MON 144B [MAGTP]: IN: Func={System.Convert.ToString(functionCode, 8)}B, BuffAddr=0x{bufferAddr:X8}, DeviceNo={System.Convert.ToString(deviceNo, 8)}B, Param1={deviceParam1}, Param2={deviceParam2}", Logger.LogLevel.Debug);

            switch (functionCode)
            {
                case MagtpFuncReadRecord:
                    // UNVERIFIED: which parameter carries the transfer size. Table 9.1 lists param2
                    // as "octal no. of words", but the linker passes param1=4096 and param2=3, and
                    // 4096 is the only value that can span the table it then indexes (count at
                    // +0x0, 0x40-byte records from +0x78). The manual's "following pages" that
                    // would settle the ND-500 parameter convention are not in the scanned set.
                    // Treating param1 as a BYTE count is therefore INFERRED - it is what the
                    // linker's own usage demands, not something read from a manual. Revisit if
                    // another caller disagrees.
                    return MagtpReadRecord(deviceNo, bufferAddr, deviceParam1);

                default:
                    // Every other function code is a real device operation (tape motion,
                    // formatting, hardware status) against hardware we do not emulate. Returning
                    // benign SUCCESS keeps callers moving; it is NOT correct, and the true return
                    // convention (status word / IO buffer format) is UNVERIFIED.
                    Logger.Log($"MON 144B [MAGTP]: Function {System.Convert.ToString(functionCode, 8)}B not implemented - returning benign SUCCESS", Logger.LogLevel.Warning);
                    return new MonitorCallResult(success: true, kFlag: false);
            }
        }

        /// <summary>MAGTP function 0B - Read-Record.</summary>
        private const uint MagtpFuncReadRecord = 0;

        /// <summary>
        /// MAGTP function 0B - Read-Record: stream <paramref name="numBytes"/> bytes from an open
        /// file into the caller's buffer, continuing from the position the caller established.
        /// </summary>
        /// <remarks>
        /// The ND linker uses this to load its DDB tables: it OPENs 'DDBTABLES-G':VTM, SETBTs the
        /// byte pointer to 0, then issues MAGTP(0, buffer, &lt;that file&gt;, ...) and immediately
        /// requires the first word of the buffer to be 1 (0xB004AFB8: "w comp2 r.0x0,$0x1", else
        /// error 0x106A). The real DDBTABLES-G06:VTM begins with 0x00000001 and carries 0x40-byte
        /// records at +0x78, which is exactly where the linker indexes - so the file image maps
        /// directly onto the buffer.
        /// </remarks>
        /// <param name="deviceNo">Open-file number to read from.</param>
        /// <param name="bufferAddr">Guest address of the destination buffer.</param>
        /// <param name="numBytes">Number of bytes to transfer.</param>
        /// <returns>The monitor call result.</returns>
        private MonitorCallResult MagtpReadRecord(uint deviceNo, uint bufferAddr, uint numBytes)
        {
            var entry = _openFileTable.Get((int)deviceNo);
            if (entry == null || !entry.InUse || entry.HostFile == null)
            {
                Logger.Log($"MON 144B [MAGTP]: Read-Record on device {System.Convert.ToString(deviceNo, 8)}B which is not an open file", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132).
                _regs.I1 = 90;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            if (numBytes == 0)
            {
                return new MonitorCallResult(success: true, kFlag: false);
            }

            // Resume at the position the caller established (the linker sets it with 74B SETBT
            // before calling), matching how 117B RFILE streams.
            int bytesRead;
            byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent((int)numBytes);
            try
            {
                entry.HostFile.Seek(entry.CurrentPosition, System.IO.SeekOrigin.Begin);
                bytesRead = entry.HostFile.Read(buffer, 0, (int)numBytes);
            }
            catch (System.IO.IOException ex)
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                Logger.Log($"MON 144B [MAGTP]: Read error on device {System.Convert.ToString(deviceNo, 8)}B: {ex.Message}", Logger.LogLevel.Warning);
                // Decimal 97 = "Transfer error" (octal 141).
                _regs.I1 = 97;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            for (int i = 0; i < bytesRead; i++)
            {
                WriteMemory8(bufferAddr + (uint)i, buffer[i]);
            }
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);

            entry.CurrentPosition = (uint)entry.HostFile.Position;

            Logger.Log($"MON 144B [MAGTP]: Read-Record {bytesRead} bytes from device {System.Convert.ToString(deviceNo, 8)}B into 0x{bufferAddr:X8}, pos={entry.CurrentPosition}", Logger.LogLevel.Debug);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
