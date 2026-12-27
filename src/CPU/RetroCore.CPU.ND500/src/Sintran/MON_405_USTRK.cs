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
        /// USTRK - SwitchUserBreak. Code 405B (octal) = 261 decimal.
        /// </summary>
        /// <remarks>
        /// Switches user-defined escape handling on and off. When it is ON, pressing the ESCAPE key
        /// is meant to transfer control to a program routine (the "user break" handler) instead of
        /// terminating the program. This is the combined form of MON 300B EUSEL (on, with address)
        /// and MON 301B DUSEL (off); all three drive the same per-terminal handler state.
        ///
        /// Input parameters:
        ///   [I] OnOffFlag - 1 = switch user escape handling ON, 0 = OFF.
        ///   [I] Address   - ND-500 program address to continue at when ESCAPE is pressed
        ///                   (only meaningful while ON).
        ///
        /// Returns: K clear on success (the program installs its handler and carries on); K set on
        /// error with the code in W1.
        ///
        /// SCOPE (honest): the handler on/off + address are RECORDED so the call succeeds and a
        /// read-back agrees. The ASYNCHRONOUS ESCAPE->transfer is NOT delivered here - a headless run
        /// never presses ESCAPE, and there is no console->PC-jump path in this emulation. See
        /// TerminalState.UserEscapeEnabled. Ported alongside nd500x mon_405B_SwitchUserBreak.c.
        /// Reference: ND-60158 Symbolic Debugger (USER-ESCAPE on ND-500, p.82).
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        internal MonitorCallResult USTRK(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint onOffFlag = (argCount > 0 && argAddresses != null && argAddresses.Length > 0)
                ? ReadMemory32(argAddresses[0]) : 0;                                  // 1 = on, 0 = off
            uint escapeAddress = (argCount > 1 && argAddresses != null && argAddresses.Length > 1)
                ? ReadMemory32(argAddresses[1]) : 0;                                  // handler address

            // USTRK carries no device number - it applies to the calling program's own terminal.
            // Device 1 == "own terminal", the same convention MON 71B/72B DESCF/EESCF use.
            const uint ownTerminal = 1;
            bool enabled = onOffFlag != 0;
            _terminalStateManager.SetUserEscapeHandler(ownTerminal, enabled, escapeAddress);

            Logger.Log(
                $"MON 405B [USTRK / SwitchUserBreak]: user escape {(enabled ? "ON" : "OFF")}, " +
                $"handler=0x{escapeAddress:X} on device {System.Convert.ToString(ownTerminal, 8)}B " +
                "(recorded; async ESCAPE->transfer not delivered headless)",
                Logger.LogLevel.Device);

            // Success: the program installs its handler and continues. K=false.
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
