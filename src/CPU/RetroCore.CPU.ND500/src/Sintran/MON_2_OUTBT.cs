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
        /// OUTBT - Write one byte to a device or file.
        /// Code 2
        ///
        /// Device routing (SINTRAN Appendix B):
        ///   0-63:   Character devices -> Console I/O
        ///   64-127: Mass storage files -> OpenFileTable lookup
        ///   1024+:  Terminals -> Console I/O
        ///   Others: Error 46 (unsupported)
        ///
        /// Input Parameters:
        ///   DeviceNumber (WORD) - Logical device number
        ///   OutputValue (WORD) - Byte to write (low 8 bits used)
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        /// </summary>
        internal MonitorCallResult OUTBT(uint argCount, uint[] argAddresses)
        {
            // Defensive check - need both INPUT params
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 2B [OUTBT / OutByte]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read device number from first parameter
            uint deviceNo = ReadMemory32(argAddresses[0]);

            // Read byte to output from second parameter
            uint byteValue = ReadMemory32(argAddresses[1]);
            byte outputByte = (byte)(byteValue & 0xFF);

            // Route by device class
            if (DeviceClassification.IsCharacterDevice(deviceNo) ||
                DeviceClassification.IsTerminal(deviceNo))
            {
                // Character device or terminal: use console I/O
                if (_consoleIO != null)
                {
                    _consoleIO.WriteChar(outputByte);
                }
                else
                {
                    // Fallback to Console
                    Console.Write((char)outputByte);
                }

                Logger.Log($"MON 2B [OUTBT / OutByte]: DeviceNo={deviceNo}, Byte=0x{outputByte:X2} -> Wrote to console", Logger.LogLevel.Device);
            }
            else if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                // Mass storage file: write to open file table
                OpenFileEntry entry = _openFileTable.Get((int)deviceNo);
                if (entry == null || !entry.InUse)
                {
                    Logger.Log($"MON 2B [OUTBT / OutByte]: DeviceNo={deviceNo}, Byte=0x{outputByte:X2} -> Error: File not open", Logger.LogLevel.Warning);
                    // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                    // (DeviceNo already passed the mass-storage range check above; this is purely a not-open check.)
                    _regs.I1 = 90;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                // Check access mode allows writing. OutByte is single-byte (sequential) I/O.
                if (entry.AccessMode == FileAccessMode.SequentialRead ||
                    entry.AccessMode == FileAccessMode.RandomRead)
                {
                    Logger.Log($"MON 2B [OUTBT / OutByte]: DeviceNo={deviceNo}, Byte=0x{outputByte:X2} -> Error: File not open for writing", Logger.LogLevel.Warning);
                    // Decimal 83 = 123B "Not open for sequential write"
                    // (ND-860228-2-EN SINTRAN III Monitor Calls, Appendix A error list).
                    //
                    // That is EXACTLY the condition detected here: the file is open, but not for the
                    // kind of write OUTBT does. The C answers the generic 174B "illegal parameter"
                    // (mon_2B_OutByte.c:70), which is true but tells the caller nothing it can act
                    // on. The C moves - see DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                    _regs.I1 = 83;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                int result = _openFileTable.WriteByte((int)deviceNo, outputByte);
                if (result < 0)
                {
                    Logger.Log($"MON 2B [OUTBT / OutByte]: DeviceNo={deviceNo}, Byte=0x{outputByte:X2} -> Error: Write failed", Logger.LogLevel.Warning);
                    // Decimal 97 = 141B "Transfer error"
                    // (ND-860228-2-EN SINTRAN III Monitor Calls, Appendix A error list).
                    //
                    // The arguments were fine and the file was open for writing - the WRITE itself
                    // failed. That is a transfer error, not an illegal parameter, and a program
                    // retrying on 141B would never retry on the C's 174B (mon_2B_OutByte.c:77).
                    // The C moves - see DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                    _regs.I1 = 97;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                Logger.Log($"MON 2B [OUTBT / OutByte]: DeviceNo={deviceNo}, Byte=0x{outputByte:X2} -> Wrote to file", Logger.LogLevel.Device);
            }
            else
            {
                // Unsupported device type
                Logger.Log($"MON 2B [OUTBT / OutByte]: DeviceNo={deviceNo}, Byte=0x{outputByte:X2} -> Error: Unsupported device", Logger.LogLevel.Warning);
                // Decimal 24 = "No such device name" (octal 030), as the C reports
                // (mon_2B_OutByte.c:91). This used to say 46 "no such file name", which points the
                // caller at a missing FILE when the complaint is the DEVICE.
                _regs.I1 = 24;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
