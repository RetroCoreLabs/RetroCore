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
        /// RELES - ReleaseResource
        /// Code 123B (octal) = 83 decimal
        ///
        /// Releases a reserved device or file. The resource can then be used
        /// by another program. Reserve with ReserveResource (MON 122B).
        ///
        /// Parameters (from MASTER reference ND-860228.2 EN):
        ///   [I] DeviceNumber (INTEGER) - Logical device number. See appendix B.
        ///   [I] IOFlag (INTEGER) - Input or output flag. 0=input part, 1=output part.
        ///
        /// Returns:
        ///   K flag set on error, error code in W1:
        ///     111 = Missing parameter (Monitor Calls.md Appendix A, line 26232)
        ///
        /// Note: per SINTRAN docs, a normal RT-program termination releases all resources,
        /// so this implementation intentionally succeeds silently even if the device was not
        /// reserved (see below) - it never actually returns "Device not reserved"
        /// (decimal 5, octal 005; Monitor Calls.md Appendix A, line 26100) at runtime.
        /// </summary>
        internal MonitorCallResult RELES(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 2 || argCount < 2)
            {
                Logger.Log($"MON 123B [RELES / ReleaseResource]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read input parameters
            uint deviceNo = ReadMemory32(argAddresses[0]);
            uint ioFlag = ReadMemory32(argAddresses[1]);

            Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")}", Logger.LogLevel.Debug);

            // Call release API
            int result = _reservationTable.Release(deviceNo, ioFlag);

            if (result < 0)
            {
                // Per SINTRAN docs, RELES should succeed silently even if device wasn't reserved
                // "A normal termination of an RT program release all resources"
                Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")} -> Was not reserved (ignored)", Logger.LogLevel.Debug);
            }
            else
            {
                Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")} -> Released", Logger.LogLevel.Machine);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
