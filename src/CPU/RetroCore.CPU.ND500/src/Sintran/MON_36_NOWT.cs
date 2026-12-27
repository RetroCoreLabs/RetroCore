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
        /// NOWT
        /// Code 36 (octal) = 30 decimal
        /// </summary>
        ///
        /// Function:
        /// Switches No Wait on and off. No Wait is useful for input from, and output to several devices simulta
        ///
        /// Input Parameters:
        ///   logicaldevicenumberofacharacterdeviceSeeappendixB - UNKNOWN
        ///   inputoroutputflagUse0forinputand1foroutput - UNKNOWN
        ///   noWaitflagUse0toswitchNoWaitoffandanyothernumbertoswitchiton - UNKNOWN
        ///   standardErrorCodeSeeappendixA - UNKNOWN
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult NOWT(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint logicaldevicenumberofacharacterdeviceSeeappendixB = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // UNKNOWN
            uint inputoroutputflagUse0forinputand1foroutput = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // UNKNOWN
            uint noWaitflagUse0toswitchNoWaitoffandanyothernumbertoswitchiton = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // UNKNOWN
            uint standardErrorCodeSeeappendixA = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // UNKNOWN

            Logger.Log($"MON 36B [NOWT / NoWait]: DeviceNo={logicaldevicenumberofacharacterdeviceSeeappendixB}, IOFlag={inputoroutputflagUse0forinputand1foroutput}, NoWaitFlag={noWaitflagUse0toswitchNoWaitoffandanyothernumbertoswitchiton} -> NotImplemented", Logger.LogLevel.Machine);

            // TODO: Implement NOWT logic
            // Switches No Wait on and off. No Wait is useful for input from, and output to several devices simulta

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(30, "NOWT", argCount, argAddresses);
        }
    }
}

#endif
