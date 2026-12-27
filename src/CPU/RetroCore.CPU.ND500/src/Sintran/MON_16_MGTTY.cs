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
        /// MGTTY
        /// Code 16 (octal) = 14 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the terminal type. The terminal type tells SINTRAN III how to handle a particular terminal. A w
        ///
        /// Input Parameters:
        ///   deviceNumber - The logical device number of the terminal. Use 1 for your own terminal in background programs.
        ///
        /// Output Parameters:
        ///   terminalType - The terminal type. See appendix H for terminal types.
        ///   K flag set on error, error code in W1
        /// <remarks>
        /// <para>
        /// Terminal type is SINTRAN STATE, not a constant. On a real system it lives in SINTRAN's
        /// per-terminal datafield and is set with the @SET-TERMINAL-TYPE command; MGTTY only
        /// REPORTS it. MON 17B MSTTY and MON 336B function 101B write it.
        /// </para>
        /// <para>
        /// 0 means NOT SET, and a program that needs VTM then ASKS the user ("Terminal type 000 is
        /// unknown. ... What is your terminal type?"). That is CORRECT SINTRAN behaviour, not a
        /// defect - do not "fix" it by inventing a type in this handler.
        /// </para>
        /// <para>
        /// There is no @SET-TERMINAL-TYPE command in the emulator yet, so the startup default
        /// comes from the ND500X_TERMINAL_TYPE environment variable, defaulting to 6. This is an
        /// emulator CHOICE in the same class as the pinned clock - it stands in for the
        /// @SET-TERMINAL-TYPE a real operator would have run. Set ND500X_TERMINAL_TYPE=0 for
        /// authentic "unset - ask me" behaviour.
        /// </para>
        /// <para>
        /// Why 6 (DEC VT100, 80 columns) as the default: the console bytes reach a real host
        /// terminal, and host terminal emulators speak VT100; and the linker's own table
        /// DDBTABLES-G06:VTM lists "6: DEC VT100 (80 columns)" in the menu it prints, so 6 is
        /// valid for the table we load. CAVEAT: the type list DIFFERS BETWEEN DDBTABLES VARIANTS -
        /// G06 lists 6/131/132/134/135, another observed variant jumps 3 -&gt; 11 with no type 6.
        /// The type-&gt;meaning mapping is NOT from a manual (Appendix H is not in the scanned
        /// document set); it is read from the DDBTABLES menu only.
        /// </para>
        /// <para>Ported from nd500x ndmonlib mon_16B_GetTerminalType.c.</para>
        /// </remarks>
        internal MonitorCallResult MGTTY(uint argCount, uint[] argAddresses)
        {
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 16B [MGTTY / GetTerminalType]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint deviceNumber = ReadMemory32(argAddresses[0]); // The logical device number of the terminal.

            // Device 0 means "own terminal" for a background program; device 1 is the console.
            if (deviceNumber == 0) deviceNumber = 1;

            // First read for a device adopts the startup default, standing in for the
            // @SET-TERMINAL-TYPE an operator would have run. Once anything has SET the type
            // (17B MSTTY, 336B 101B), that value wins and round-trips.
            int terminalType = _terminalStateManager.GetTerminalType(deviceNumber);
            if (terminalType == 0)
            {
                terminalType = TerminalTypeStartupDefault();
                if (terminalType != 0)
                {
                    _terminalStateManager.SetTerminalType(deviceNumber, terminalType);
                }
            }

            // --- OUTPUT PARAMETERS ---
            // [O] TerminalType (ND-500 INTEGER = 32-bit word)
            WriteMemory32(argAddresses[1], (uint)terminalType);

            Logger.Log($"MON 16B [MGTTY / GetTerminalType]: deviceNumber={deviceNumber} -> terminalType={terminalType}", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>DEC VT100 (80 columns) - see the MGTTY remarks for why this is the default.</summary>
        private const int MonTerminalTypeDefault = 6;

        /// <summary>
        /// The terminal type a device adopts on its first MGTTY.
        /// </summary>
        /// <returns>The startup default terminal type; 0 means "leave unset, ask the user".</returns>
        /// <remarks>
        /// Now resolved from the <c>terminal_type</c> configuration key (see
        /// SintranEmulation.Config.cs), falling back to the deprecated ND500X_TERMINAL_TYPE
        /// environment variable so existing invocations keep working. Instance rather than static
        /// because the value is per-emulation state, not per-process - and because a static read of
        /// the environment freezes at type initialisation, which is precisely the defect the
        /// configuration migration is removing.
        ///
        /// REMEMBER WHICH LANE THIS IS. On the real-SINTRAN lane the MON is forwarded and this
        /// method is never reached; SET-TERMINAL-TYPE at the SINTRAN level is the setting that
        /// matters there. See the remarks on SintranEmulation.Config.cs.
        /// </remarks>
        private int TerminalTypeStartupDefault()
        {
            return ResolveTerminalTypeDefault();
        }
    }
}

#endif
