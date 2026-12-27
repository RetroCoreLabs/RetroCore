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
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// RESRV - ReserveResource
        /// Code 122B (octal) = 82 decimal
        ///
        /// Reserves a device or file for your program only.
        /// Release it with ReleaseResource (MON 123B).
        ///
        /// Parameters (from MASTER reference ND-860228.2 EN):
        ///   [I] DeviceNo (INTEGER2) - Logical device number. See appendix B.
        ///   [I] IOFlag (INTEGER2) - Input/output flag. 0=input part, 1=output part.
        ///   [I] WaitFlag (INTEGER2) - Wait flag. 0=wait if reserved, 1=return status value.
        ///   [O] Status (INTEGER2) - Return status (output). Only used if WaitFlag=1.
        ///                           Negative=already reserved.
        ///
        /// Returns:
        ///   K flag set on error, error code in W1:
        ///     111 = Missing parameter (Monitor Calls.md Appendix A, line 26232)
        ///     133 = Device already reserved (line 26254)
        /// </summary>
        internal MonitorCallResult RESRV(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 3 || argCount < 3)
            {
                Logger.Log($"MON 122B [RESRV / ReserveResource]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read input parameters
            uint deviceNo = ReadMemory32(argAddresses[0]);
            uint ioFlag = ReadMemory32(argAddresses[1]);
            uint waitFlag = ReadMemory32(argAddresses[2]);

            Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")}, WaitFlag={waitFlag}", Logger.LogLevel.Debug);

            // Call reservation API
            int result = _reservationTable.Reserve(deviceNo, ioFlag, waitFlag == 0);

            // If waitFlag != 0 and we have a status output parameter, write result
            if (waitFlag != 0 && argCount > 3)
            {
                WriteMemory32(argAddresses[3], (uint)result);
                Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo} -> Status={result}", Logger.LogLevel.Debug);
            }

            if (result < 0)
            {
                Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")} -> Failed (reserved by other)", Logger.LogLevel.Machine);
                // Decimal 133 = "Device already reserved" (octal 205). Monitor Calls.md Appendix A, line 26254.
                _regs.I1 = 133;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")} -> Reserved", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
