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
        /// DUSEL (StopEscapeHandling)
        /// Code 301 (octal) = 193 decimal
        /// </summary>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the argument words.</param>
        /// <returns>Success with K clear - the program's escape handling reverts to normal.</returns>
        /// <remarks>
        /// <para>
        /// Switches user-defined escape handling back OFF, so ESCAPE terminates the program again
        /// instead of transferring to its handler. Takes NO parameters (ND-860228-2 p.490), which
        /// is the whole difference from 300B EUSEL.
        /// </para>
        /// <para>
        /// THE STORED HANDLER ADDRESS SURVIVES THIS CALL. TerminalState.SetUserEscapeHandler keeps
        /// the address when disabling, so a later 300B or 405B that switches handling on without
        /// supplying a fresh address behaves like SINTRAN's last-handler - the same rule 405B
        /// already relies on. A test asserting that is the one that fails the day the two
        /// architectures drift onto separate storage.
        /// </para>
        /// <para>
        /// EUSEL/DUSEL are the ND-100 form of this facility; MON 405B USTBRK is the ND-500 form
        /// and is 300B and 301B combined behind an on/off flag. The manual's overview tables get
        /// that backwards - the body pages (p.442, p.490, p.500) are the specific statements.
        /// Per-run state: "user-defined escape handling stops when a program terminates".
        /// </para>
        /// <para>
        /// SCOPE: the on/off state is RECORDED. The asynchronous ESCAPE-to-handler transfer is not
        /// delivered by either emulator, which is why the registry status is InProgress.
        /// Ported from nd500x ndmonlib mon_301B_StopEscapeHandling.c.
        /// </para>
        /// </remarks>
        internal MonitorCallResult DUSEL(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            // None - 301B takes no arguments.

            // Device 1 == "own terminal", as in 300B and 405B.
            const uint ownTerminal = 1;

            // address 0 = "do not overwrite the stored handler", see the remarks above.
            _terminalStateManager.SetUserEscapeHandler(ownTerminal, false, 0);

            Logger.Log(
                $"MON 301B [DUSEL / StopEscapeHandling]: user escape OFF on device " +
                $"{System.Convert.ToString(ownTerminal, 8)}B (stored handler address kept)",
                Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
