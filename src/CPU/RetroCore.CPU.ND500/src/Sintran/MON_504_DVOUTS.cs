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
        private const int MAX_OUTPUTSTRING_LENGTH = 2048;

        /// <summary>
        /// DVOUTS - OutputString
        /// Code 504B (octal) = 324 decimal
        ///
        /// Writes a string to a device, e.g. a terminal or an opened file.
        /// This is the most efficient way to output strings on the ND-500.
        ///
        /// Parameters:
        ///   [I] DeviceNo (INTEGER2) - Logical device number, e.g. a file number.
        ///       Use 1 for your own terminal. Use SINTRAN III open file number for files.
        ///   [I] NoOfBytes (INTEGER2) - Number of bytes to write (max 2048).
        ///   [I] Buffer (STRING) - String to be output.
        ///
        /// Returns:
        ///   K flag set on error, error code in W1
        /// </summary>
        internal MonitorCallResult DVOUTS(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 3 || argCount < 3)
            {
                Logger.Log($"MON 504B [DVOUTS / OutputString]: argCount={argCount} -> Error: Missing parameters (need 3)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read device number
            uint deviceNo = ReadMemory32(argAddresses[0]);

            // Read number of bytes to write
            uint noOfBytes = ReadMemory32(argAddresses[1]);

            // Read buffer address
            uint bufferAddr = argAddresses[2];

            // Identify device type
            string devType = "unknown";
            if (DeviceClassification.IsCharacterDevice(deviceNo)) devType = "character";
            else if (DeviceClassification.IsTerminal(deviceNo)) devType = "terminal";
            else if (DeviceClassification.IsMassStorageFile(deviceNo)) devType = "file";

            Logger.Log($"MON 504B [DVOUTS]: IN: DeviceNo={deviceNo} ({System.Convert.ToString(deviceNo, 8)}o), NoOfBytes={noOfBytes}, BufferAddr=0x{bufferAddr:X8}", Logger.LogLevel.Debug);
            Logger.Log($"MON 504B [DVOUTS]:     DeviceType={devType}", Logger.LogLevel.Debug);

            // Clamp to max length
            if (noOfBytes > MAX_OUTPUTSTRING_LENGTH)
            {
                Logger.Log($"MON 504B [DVOUTS]: NoOfBytes {noOfBytes} exceeds max {MAX_OUTPUTSTRING_LENGTH}, clamping", Logger.LogLevel.Warning);
                noOfBytes = MAX_OUTPUTSTRING_LENGTH;
            }

            // Validate device
            if (!DeviceClassification.IsCharacterDevice(deviceNo) &&
                !DeviceClassification.IsTerminal(deviceNo) &&
                !DeviceClassification.IsMassStorageFile(deviceNo))
            {
                Logger.Log($"MON 504B [DVOUTS / OutputString]: DeviceNo={deviceNo} -> Error: Unsupported device", Logger.LogLevel.Warning);
                // Decimal 24 = "No such device name" (octal 030), as the C reports.
                _regs.I1 = 24;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // For mass storage files, verify the file is open
            if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                OpenFileEntry entry = _openFileTable.Get((int)deviceNo);
                if (entry == null || !entry.InUse)
                {
                    Logger.Log($"MON 504B [DVOUTS / OutputString]: DeviceNo={deviceNo} -> Error: File not open", Logger.LogLevel.Warning);
                    // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                    // (DeviceNo already passed the mass-storage range check above; this is purely a not-open check.)
                    _regs.I1 = 90;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                // Check the access mode allows writing. Without this a file opened READ-ONLY
                // accepted output and reported success, and the bytes went nowhere
                // (mon_504B_OutputString.c:141-146 refuses it).
                if (entry.AccessMode == FileAccessMode.SequentialRead ||
                    entry.AccessMode == FileAccessMode.RandomRead)
                {
                    Logger.Log($"MON 504B [DVOUTS / OutputString]: DeviceNo={deviceNo} -> Error: File not open for writing", Logger.LogLevel.Warning);
                    // Decimal 124 = "Illegal parameter" (octal 174), as the C reports.
                    _regs.I1 = 124;
                    return new MonitorCallResult(success: false, kFlag: true);
                }
            }

            // Read string from memory and log content
            byte[] buffer = new byte[noOfBytes];
            for (uint i = 0; i < noOfBytes; i++)
            {
                buffer[i] = ReadMemory8(bufferAddr + i);
            }

            // Log the string content (sanitized for display)
            if (noOfBytes > 0)
            {
                int displayLen = (int)System.Math.Min(noOfBytes, 64);
                char[] displayBuf = new char[displayLen];
                for (int i = 0; i < displayLen; i++)
                {
                    byte c = buffer[i];
                    displayBuf[i] = (c >= 0x20 && c < 0x7F) ? (char)c : '.';
                }
                string content = new string(displayBuf);
                string suffix = noOfBytes > 64 ? "..." : "";

                Logger.Log($"MON 504B [DVOUTS]:     Content: \"{content}\"{suffix}", Logger.LogLevel.Debug);

                // Hex dump of first 32 bytes
                int hexCount = (int)System.Math.Min(noOfBytes, 32);
                string hex = System.BitConverter.ToString(buffer, 0, hexCount).Replace("-", " ");
                Logger.Log($"MON 504B [DVOUTS]:     Hex: {hex}", Logger.LogLevel.Debug);
            }

            // Output the string
            for (uint i = 0; i < noOfBytes; i++)
            {
                WriteCharToDevice(deviceNo, buffer[i]);
            }

            // SUCCESS: DVOUTS is output-only. All three parameters are inputs (see the
            // 504B_OutputString.yaml spec / ND-860228.2 EN p.383 - DeviceNo/NoOfBytes/
            // Buffer are all io:I, there is NO output register or output parameter, unlike
            // the sibling 503B DVINST which has an explicit io:O NoOfBytesRet). So W1/I1 is
            // NOT written on the success path - it is left exactly as the caller had it.
            // This matches the nd500x C reference (leaves I1 unchanged) and real NC, which
            // keeps a live pointer in I1 across this call and continues to use it. Zeroing
            // I1 here (the old behaviour) clobbered that pointer and shifted NC's downstream
            // heap layout - the confirmed cross-emulator divergence at the DVOUTS site.
            // (Error paths above still set I1 to the error code, per the K-flag convention.)

            Logger.Log($"MON 504B [DVOUTS / OutputString]: DeviceNo={deviceNo}, NoOfBytes={noOfBytes} -> Wrote {noOfBytes} bytes", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
