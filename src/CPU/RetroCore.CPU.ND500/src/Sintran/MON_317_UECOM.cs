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
        /// UECOM
        /// Code 317 (octal) = 207 decimal
        /// </summary>
        ///
        /// Function:
        /// Executes a SINTRAN III command. Specify the command name and the parameters
        /// as a text string.
        ///
        /// - An error message is output if an error occurs. The program does not terminate.
        /// - Some commands may destroy your program.
        /// - Some commands have output, e.g. @LIST-FILES. This is displayed on the terminal.
        ///
        /// Input Parameters:
        ///   [I] Command (STRING): SINTRAN III command to execute
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        ///
        /// Note: This is a stub implementation that logs the command but doesn't execute it.
        /// SINTRAN III command execution is not implemented.
        internal MonitorCallResult UECOM(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 1 || argCount < 1)
            {
                Logger.Log($"MON 317B [UECOM / ExecuteCommand]: argCount={argCount} -> Error: Missing parameters (need 1)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read command string from memory. The 317B UECOM command argument is a STRING
            // DESCRIPTOR {maxlen:4, ptr:4} (confirmed via nc-a06 disassembly: NC builds the
            // command at a local buffer and passes a {0x80, &string} descriptor). Reading the
            // arg slot directly (ReadSintranString) yields the maxlen bytes 0x00.. and returns
            // empty - that was the handler bug on both C# and the C reference. Decode the
            // descriptor and follow the pointer to the real command (e.g. NC A06 issues "NC-A"
            // to re-invoke itself as the next compiler pass).
            string command = ReadDescriptorString(argAddresses[0], 256);

            Logger.Log($"MON 317B [UECOM]: IN: Command='{command}'", Logger.LogLevel.Debug);

            // Nested subsystem invocation (e.g. NC's CAT-500 back-end "CAT-CAT5-B"): if the
            // frontend registered a runner, let it resolve and run the named program re-entrantly,
            // sharing this file table, so the back-end actually produces its output.
            // Contract, matching nd500x: 0 = ran ok, < 0 = not a known program (fall back to the
            // benign stub below), > 0 = the program ran but failed.
            if (ExecuteCommandHook != null)
            {
                int r = ExecuteCommandHook(command);
                if (r == 0)
                {
                    Logger.Log($"MON 317B [UECOM]: nested '{command}' completed", Logger.LogLevel.Machine);
                    return new MonitorCallResult(success: true, kFlag: false);
                }
                if (r > 0)
                {
                    Logger.Log($"MON 317B [UECOM]: nested '{command}' failed ({r})", Logger.LogLevel.Warning);
                    // Decimal 124 = "Illegal parameter" (octal 174).
                    _regs.I1 = 124;
                    return new MonitorCallResult(success: false, kFlag: true);
                }
                // r < 0: not a known program - fall through to benign stub success.
            }

            // No runner registered (or the name is not a program): return success without doing
            // anything, which is what the C stub does.
            //
            // WHEN YOU IMPLEMENT THE NESTED RUN, READ THIS FIRST [nd500x 2026-07-27].
            // The C port hit a crash that took a long time to attribute: a nested 317B UECOM
            // DOM load overwrote the emulator-side PHYSICAL SEGMENT TABLE and the per-domain
            // CAPABILITY tables that the CALLER's domain still referenced. Saving and restoring
            // guest RAM plus the CPU registers around the nested run is NOT enough - the caller
            // came back translating its own virtual addresses through the sub-program's tables.
            // Measured there: in CAT-CAT5-B's domain, VA 0x08022B8C mapped to PA 0x00042B8C
            // (heap vars, MAXL=0x17) before the nested child and to PA 0x00052B8C (zeros)
            // after, so heap vars, the THA vector and LL/HL all read as zero, producing a
            // double STO whose second raise landed on a handler-context THA with no entry 27.
            // It presented as "no trap handler at THA[27] / stack overflow" and as a missing
            // heap pre-establishment; it was neither - the vendor runtime establishes its heap
            // itself via its own STO handler and MON 422B GSWSP, and that works.
            //
            // THIS EMULATOR HAS THE SAME EXPOSURE: CpuND500.MMU.cs keeps the physical segment
            // table and the 256-domain PCB capability tables as C# structures OUTSIDE guest
            // RAM, so a RAM snapshot does not cover them. Snapshot and restore those tables
            // around any nested run, exactly as nd500x's nd500_mmu_state_save/_restore does.
            //
            // Better still, this whole exposure disappears if the MMU is changed to walk
            // SINTRAN's REAL physical segment table in guest memory - the address arrives in
            // control-store cell PSTBASE (0o21), patched at CS-load time (see the carve in
            // OctobusND5000Station.ConfigureMailboxFromControlStore). Tables that live in RAM
            // are covered by a RAM snapshot for free.
            //
            // DO NOT port anything from nd500x docs/NC_CRASH_0x08023EA4_ROOTCAUSE.md UPDATEs
            // 76/76b/77 - they misattribute the victim (CAT-CAT5-B at nest depth 2, not
            // top-level NC-A06) and wrongly claim NC lacks a trap-27 handler. The correct
            // write-up is nd500x docs/HANDOFF-NC-HEAP-CRASH-2026-07-27.md sections 2b/2c.

            Logger.Log($"MON 317B [UECOM]: OUT: Command logged (execution not implemented)", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
