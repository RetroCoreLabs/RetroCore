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
        /// EUSEL - SetEscapeHandling. Code 300 (octal) = 192 decimal.
        /// </summary>
        /// <remarks>
        /// Enables user-defined escape handling: pressing ESCAPE transfers control to a routine
        /// in the program instead of terminating it.
        ///
        /// Input parameters (ND-860228-2 SINTRAN III Monitor Calls, p.442):
        ///   [I] EscapeHandler (INTEGER) - "contents of the start of the escape-handler routine".
        ///       The manual's own MAC example annotates it "LDA PROG %Address of user escape
        ///       handler routine", so the value passed is the handler's ADDRESS, and that is how
        ///       it is recorded here.
        ///
        /// Returns: K clear on success; standard error code otherwise (appendix A).
        ///
        /// Manual facts that are not obvious from the call number:
        ///   - The overview table on p.047 marks 300B for BOTH architectures, but the body page is
        ///     the specific statement and it says ASSEMBLY-500 "Not available", gives a MAC
        ///     example, and its footer reads "ND-100 | All users | Background programs".
        ///     EUSEL/DUSEL are the ND-100 form of this facility.
        ///   - The ND-500 form is MON 405B USTBRK (p.500/501): CALLG example, footer "ND-500 | All
        ///     users | All programs", MAC "Not available". It takes the on/off flag and the
        ///     address as two parameters - 405B is 300B and 301B combined.
        ///   - "The normal escape handling is reset when the program aborts", so this state is
        ///     per-run rather than persistent.
        ///
        /// All three calls drive ONE per-terminal handler state; see TerminalState's
        /// UserEscape* members and MON_405_USTRK.
        ///
        /// SCOPE (honest): the handler on/off + address are RECORDED so the call succeeds and a
        /// read-back agrees. The ASYNCHRONOUS ESCAPE-to-handler transfer is NOT delivered - a
        /// headless run never presses ESCAPE and there is no console-to-PC-jump path in this
        /// emulation. That is why the registry status is InProgress, not Validated.
        ///
        /// PARAMETER WIDTH, UNVERIFIED FOR ND-100: this reads a 32-bit word like every other
        /// handler here. On the ND-100 an INTEGER is 16 bits and MON 300B takes its argument in
        /// the A register rather than through a parameter list, so an ND-100 caller may need a
        /// different read. Nothing is guessed - the ND-500 path is what is exercised.
        ///
        /// Ported from nd500x ndmonlib mon_300B_SetEscapeHandling.c.
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        internal MonitorCallResult EUSEL(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint escapeAddress = (argCount > 0 && argAddresses != null && argAddresses.Length > 0)
                ? ReadMemory32(argAddresses[0]) : 0;                       // handler address

            // No device number in this call - it applies to the calling program's own terminal.
            // Device 1 == "own terminal", the convention MON 71B/72B DESCF/EESCF use.
            const uint ownTerminal = 1;
            _terminalStateManager.SetUserEscapeHandler(ownTerminal, true, escapeAddress);

            Logger.Log(
                $"MON 300B [EUSEL / SetEscapeHandling]: user escape ON, handler=0x{escapeAddress:X} " +
                $"on device {System.Convert.ToString(ownTerminal, 8)}B " +
                "(recorded; async ESCAPE->transfer not delivered headless)",
                Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
