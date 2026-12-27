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
        /// OSIZE - OutBufferSpace
        /// Code 67B (octal) = 55 decimal
        ///
        /// Gets the number of free bytes in the output buffer (number of bytes
        /// which can be written before the program must wait).
        ///
        /// Note: Not available for internal devices.
        ///
        /// Parameters:
        ///   [I] DeviceNumber (INTEGER2) - Logical device number. Use 1 for your own terminal.
        ///   [O] NoOfBytes (INTEGER2) - Number of free bytes in output buffer (returned in W1).
        ///
        /// Returns:
        ///   K flag set on error, error code in W1
        /// </summary>
        internal MonitorCallResult OSIZE(uint argCount, uint[] argAddresses)
        {
            // Read device number
            // Defensive check for argument count (mon_67B_OutBufferSpace.c:33-37). Without it a
            // call with no arguments read the device number from ADDRESS 0 and answered for
            // whatever device that happened to name.
            if (argCount < 1 || argAddresses == null || argAddresses.Length < 1)
            {
                Logger.Log($"MON 67B [OSIZE / OutBufferSpace]: Missing parameters (need 1, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint deviceNo = ReadMemory32(argAddresses[0]);

            // Validate device - file numbers are not allowed
            if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                Logger.Log($"MON 67B [OSIZE / GetBufferSize]: DeviceNo={deviceNo} -> Error: File numbers not supported", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                // A mass-storage file number given to a device-only call is an illegal parameter
                // value (not a "bad file number"): matches the C reference mon_67B_OutBufferSpace.c
                // (is_mass_storage_file -> MON_ERR_ILLEGAL_PARAMETER).
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // For emulation, we always report a large buffer available
            // since we don't actually have output buffer constraints
            const uint DEFAULT_BUFFER_SIZE = 2048;
            uint noOfBytes = DEFAULT_BUFFER_SIZE;

            // Return result in W1 register
            _regs.I1 = noOfBytes;

            // Also write to output parameter if provided
            if (argCount >= 2 && argAddresses != null && argAddresses.Length >= 2)
            {
                WriteMemory32(argAddresses[1], noOfBytes);
            }

            Logger.Log($"MON 67B [OSIZE / GetBufferSize]: DeviceNo={deviceNo} -> {noOfBytes} bytes free", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
