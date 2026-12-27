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
        /// <summary>
        /// M8OUT - OutUpTo8Bytes
        /// Code 22B (octal) = 18 decimal
        ///
        /// Writes up to 8 characters to a device, e.g. a terminal or an internal device.
        /// Writing terminates when a character with value 0 is found. The 0 byte is not output.
        ///
        /// Note: Only for terminals, TADs, internal devices, and synchronous modems.
        /// File numbers are illegal.
        ///
        /// Parameters:
        ///   [I] DeviceNo (INTEGER) - Logical device number. Use 1 for your own terminal.
        ///   [I] OutData (STRING) - The 8 characters to be written (stops at first 0 byte).
        ///
        /// Returns:
        ///   K flag set on error, error code in W1
        /// </summary>
        internal MonitorCallResult M8OUT(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count. Without it the call read the device number and
            // the buffer address from ADDRESS 0 and wrote whatever happened to be there. The C
            // refuses the call (mon_22B_OutUpTo8Bytes.c:28-32).
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 22B [M8OUT / OutUpTo8Bytes]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint deviceNo = ReadMemory32(argAddresses[0]);

            // Read data address - the 8 bytes are at this address
            uint dataAddr = argAddresses[1];

            // File numbers are illegal for this call
            if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                Logger.Log($"MON 22B [M8OUT / OutUpTo8Bytes]: DeviceNo={deviceNo} -> Error: File numbers not allowed", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                // A mass-storage file number given to a device-only call is an illegal parameter
                // value (not a "bad file number"): matches the C reference mon_22B_OutUpTo8Bytes.c
                // (is_mass_storage_file -> MON_ERR_ILLEGAL_PARAMETER).
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Anything that is neither a character device nor a terminal is refused. Without this
            // the write fell through to a helper that quietly does nothing for an unknown device,
            // so a bad device number returned SUCCESS having written nothing at all - worse than a
            // wrong error code. The C checks it (mon_22B_OutUpTo8Bytes.c:52-55).
            if (!DeviceClassification.IsCharacterDevice(deviceNo) &&
                !DeviceClassification.IsTerminal(deviceNo))
            {
                Logger.Log($"MON 22B [M8OUT / OutUpTo8Bytes]: Unsupported device {System.Convert.ToString(deviceNo, 8)}o", Logger.LogLevel.Warning);
                // Decimal 24 = "No such device name" (octal 030).
                _regs.I1 = 24;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read and output up to 8 bytes, stopping at 0
            int bytesWritten = 0;
            for (int i = 0; i < 8; i++)
            {
                byte b = ReadMemory8(dataAddr + (uint)i);
                if (b == 0)
                {
                    break;  // Stop at 0 byte
                }
                WriteCharToDevice(deviceNo, b);
                bytesWritten++;
            }

            Logger.Log($"MON 22B [M8OUT / OutUpTo8Bytes]: DeviceNo={deviceNo} -> Wrote {bytesWritten} bytes", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Helper method to write a character to a device using _consoleIO.
        /// </summary>
        private void WriteCharToDevice(uint deviceNo, byte ch)
        {
            if (DeviceClassification.IsCharacterDevice(deviceNo) ||
                DeviceClassification.IsTerminal(deviceNo))
            {
                if (_consoleIO != null)
                {
                    _consoleIO.WriteChar(ch);
                }
                else
                {
                    System.Console.Write((char)ch);
                }
            }
            else if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                _openFileTable.WriteByte((int)deviceNo, ch);
            }
        }
    }
}

#endif
