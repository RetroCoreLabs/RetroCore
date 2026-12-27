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
        /// LEAVE
        /// Code 0
        /// </summary>
        ///
        /// Function:
        /// Exits from a program. Control is returned to SINTRAN III.
        ///
        /// Monitor call format:
        ///   MON 0
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   None (program terminates)
        ///
        /// Rules:
        /// 1. Callable from background, foreground, and FORTRAN.
        /// 2. All open files are closed.
        /// 3. Reserved devices are released.
        /// 4. The termination routines of the terminated program are executed.
        internal MonitorCallResult LEAVE(uint argCount, uint[] argAddresses)
        {
            Logger.Log("MON 0B [LEAVE / ExitFromProgram]: -> Program terminating", Logger.LogLevel.Machine);

            // No console output here - the calling program is responsible for
            // printing termination messages BEFORE calling MON 0.

            // "Background programs close all files not set permanently open" - this was a doc
            // comment on both sides and never code. Without it, a program that wrote a file and
            // exited without an explicit MON 43B CLOSE left the host FileStream open with its
            // buffered writes UNFLUSHED, so the output was silently lost.
            // RT programs are documented to keep their files open across LEAVE; that distinction
            // is not tracked yet, so this always closes (correct for the background/batch case
            // this emulator actually runs). Ported from nd500x ndmonlib mon_0B_ExitFromProgram.c.
            int closed = _openFileTable.CloseAllForExit();

            // Only the top-level program's exit clears device reservations; a nested exit must not
            // touch the caller's state.
            if (_openFileTable.CurrentGeneration == 0)
            {
                _reservationTable.Reset();
            }

            if (closed > 0)
            {
                Logger.Log($"MON 0B [LEAVE / ExitFromProgram]: closed {closed} open file(s) on exit", Logger.LogLevel.Machine);
            }

            return MonitorCallResult.CreateHalt("MON 0B LEAVE - Program exit");
        }
    }
}

#endif
