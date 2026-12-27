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
        /// UELOG (User Environment login)
        /// Code 320 (octal) = 208 decimal
        ///
        /// Logs a user into a User Environment (sibling of UECOM 317B / UEADM 321B).
        ///
        /// PARITY NOTE (mirrors nd500x ndmonlib mon_320B_UELogin.c): byte-verified
        /// non-load-bearing in the FraTor ND-500 tools - both callers (convert-dom-a03,
        /// linker-b01) execute clrk (clear the error flag) immediately after the call and
        /// return, DISCARDING the result. So a benign success stub satisfies them. The exact
        /// argument meaning is UNVERIFIED (a single word, observed 0x24), so we do not act on it.
        /// </summary>
        internal MonitorCallResult UELOG(uint argCount, uint[] argAddresses)
        {
            uint arg = (argCount > 0 && argAddresses != null && argAddresses.Length > 0)
                ? ReadMemory32(argAddresses[0]) : 0;
            Logger.Log($"MON 320B [UELOG / UELogin]: benign success stub (result discarded by callers; arg={arg})", Logger.LogLevel.Debug);
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
