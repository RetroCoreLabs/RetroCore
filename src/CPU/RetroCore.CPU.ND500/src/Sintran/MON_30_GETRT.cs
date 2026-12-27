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
        /// SINTRAN WINDOW SEGMENT (Segment 31)
        ///
        /// ARCHITECTURAL NOTE:
        /// In the real ND-500 system, RT descriptions are stored in ND-100 memory, not ND-500
        /// memory. The ND-100 runs SINTRAN III and manages all RT scheduling. When the ND-100
        /// suspends an ND-500 process, it saves the ND-500 registers into the RT description
        /// (fields DPREG-DBREG). The ND-500 accesses this structure through shared memory or
        /// a memory-mapped window to ND-100 space.
        ///
        /// We use Segment 31 (0x1F) as the "SINTRAN Window" - a region that maps to ND-100
        /// system tables. This is architecturally correct because:
        /// - Segment 31 is reserved for system use (not user program space)
        /// - It provides a clean separation between user data and SINTRAN data
        /// - It can later be replaced with actual ND-100 memory when integrating emulators
        ///
        /// IMPORTANT: The emulator must ensure segment 31 has valid MMU mappings:
        /// - DC[31] must point to a valid physical segment in the PST
        /// - Physical memory must be allocated for this segment
        /// - The segment must be readable/writable by user code (for accessing RT descriptions)
        ///
        /// Reference: ND-05.009.4 EN (ND-500 Reference Manual) - Memory Management
        /// </summary>
        private const uint SINTRAN_SEGMENT = 31;
        private const uint SINTRAN_BASE = 0xF8000000;           // Segment 31 base address
        private const uint RT_DESCRIPTION_OFFSET = 0x00001000;  // Offset within SINTRAN segment
        private const uint RT_DESCRIPTION_ADDR = SINTRAN_BASE | RT_DESCRIPTION_OFFSET;  // = 0xF8001000

        /// <summary>
        /// RT-Description structure size: 26 words × 4 bytes = 104 bytes on ND-500.
        /// </summary>
        private const int RT_DESCRIPTION_SIZE_WORDS = 26;

        /// <summary>
        /// Track if RT description has been initialized.
        /// </summary>
        private bool _rtDescriptionInitialized = false;

        /// <summary>
        /// GETRT (GetOwnRTAddress)
        /// Code 30 (octal) = 24 decimal = 0x18 hex
        ///
        /// Gets the address of the calling program's RT description.
        /// Background programs get the RT description address of the
        /// RT program which controls the terminal.
        ///
        /// For RT programs (execMode=3), this returns a pointer to the
        /// RT description structure which contains scheduling and timing
        /// information.
        ///
        /// Output Parameters:
        ///   RTDescrAddress - RT description address (returned in W1 register)
        ///
        /// RT-Description Structure (26 words / 104 bytes on ND-500):
        ///   Offset 0:  TLINK      - Time queue link (0 if not in time queue)
        ///   Offset 1:  STATE_PRIO - Bits 0-7: priority, Bits 8-13: state flags
        ///   Offset 2:  DTIM1      - Scheduled time (high word)
        ///   Offset 3:  DTIM2      - Scheduled time (low word)
        ///   Offset 4:  DTN1       - Time interval (high word)
        ///   Offset 5:  DTN2       - Time interval (low word)
        ///   Offset 6:  STADR      - Start address (entry point)
        ///   Offset 7:  SEGM       - Segment numbers (packed)
        ///   Offset 8:  DPREG      - Saved P register (program counter)
        ///   Offset 9:  DXREG      - Saved X register
        ///   Offset 10: DTREG      - Saved T register
        ///   Offset 11: DAREG      - Saved A register
        ///   Offset 12: DDREG      - Saved D register
        ///   Offset 13: DLREG      - Saved L register
        ///   Offset 14: DSREG      - Saved status register
        ///   Offset 15: DBREG      - Saved B register
        ///   Offset 16: WLINK      - Waiting queue link
        ///   Offset 17: ACTSEG1    - Active segment 1
        ///   Offset 18: ACTSEG2    - Active segment 2
        ///   Offset 19: ACTPRI     - Actual priority
        ///   Offset 20: BRESLINK   - Reservation queue head
        ///   Offset 21: RSEGM      - Reserved segment info
        ///   Offset 22-25: BITMAP  - Segment bitmap words
        ///
        /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
        /// Reference: SINTRAN/OS/02-QUEUE-STRUCTURES-DETAILED.md
        /// </summary>
        internal MonitorCallResult GETRT(uint argCount, uint[] argAddresses)
        {
            // Initialize RT description structure if not already done
            if (!_rtDescriptionInitialized)
            {
                InitializeRTDescription();
                _rtDescriptionInitialized = true;
            }

            // Return RT description address in W1 register
            SetI1(RT_DESCRIPTION_ADDR);

            // Also write to output parameter if provided (for HLL compatibility)
            if (argCount > 0 && argAddresses != null && argAddresses.Length > 0 && argAddresses[0] != 0)
            {
                WriteMemory32(argAddresses[0], RT_DESCRIPTION_ADDR);
            }

            Logger.Log($"MON 30B [GETRT / GetOwnRTAddress]: -> RTDescrAddress=0x{RT_DESCRIPTION_ADDR:X8}", Logger.LogLevel.Machine);

            // K=false indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Initialize the RT-Description structure at RT_DESCRIPTION_ADDR.
        /// This creates a simulated RT description for the emulated process.
        /// </summary>
        private void InitializeRTDescription()
        {
            uint addr = RT_DESCRIPTION_ADDR;
            uint currentPC = _regs.PC;
            uint currentDomain = _regs.CED;

            // Default priority (100 = reasonable middle priority)
            const uint DEFAULT_PRIORITY = 100;

            // STATUS word (offset 1) bit definitions per ND-60062-01D-EN page 289:
            //   Bit 0-7:  Priority (0-255, 255 = highest)
            //   Bit 8-9:  Ring
            //   Bit 10:   Not used
            //   Bit 11:   5ABS   - Absolute time scheduling
            //   Bit 12:   5INT   - Periodic program
            //   Bit 13:   5RWAIT - Voluntarily waiting (RTWT)
            //   Bit 14:   5REP   - Repeat after termination
            //   Bit 15:   5WAIT  - Waiting for I/O transfer
            // For a running program: no flags set, just priority
            uint statePrio = DEFAULT_PRIORITY;

            // Offset 0: TLINK - Not in time queue
            WriteMemory32(addr + 0 * 4, 0);

            // Offset 1: STATE/PRIORITY
            WriteMemory32(addr + 1 * 4, statePrio);

            // Offset 2-3: DTIM (scheduled time) - Not scheduled
            WriteMemory32(addr + 2 * 4, 0);
            WriteMemory32(addr + 3 * 4, 0);

            // Offset 4-5: DTN (time interval) - No interval
            WriteMemory32(addr + 4 * 4, 0);
            WriteMemory32(addr + 5 * 4, 0);

            // Offset 6: STADR - Start address (use current PC as proxy)
            WriteMemory32(addr + 6 * 4, currentPC);

            // Offset 7: SEGM - Segment numbers (current domain in low byte)
            WriteMemory32(addr + 7 * 4, currentDomain & 0xFF);

            // Offset 8-15 (decimal) = 10-17 (octal): Saved registers (P, X, T, A, D, L, S, B)
            // Per SINTRAN III System Documentation (ND-60062-01D-EN), page 290:
            // "All registers of the current RT-program are saved in these locations
            //  IF IT IS INTERRUPTED."
            //
            // Since our program is actively running (not interrupted), these fields
            // should be 0. The actual register values are in the CPU, not here.
            // These only get populated when the scheduler suspends the RT program.
            WriteMemory32(addr + 8 * 4, 0);               // DPREG - Only set when interrupted
            WriteMemory32(addr + 9 * 4, 0);               // DXREG - Only set when interrupted
            WriteMemory32(addr + 10 * 4, 0);              // DTREG - Only set when interrupted
            WriteMemory32(addr + 11 * 4, 0);              // DAREG - Only set when interrupted
            WriteMemory32(addr + 12 * 4, 0);              // DDREG - Only set when interrupted
            WriteMemory32(addr + 13 * 4, 0);              // DLREG - Only set when interrupted
            WriteMemory32(addr + 14 * 4, 0);              // DSREG - Only set when interrupted
            WriteMemory32(addr + 15 * 4, 0);              // DBREG - Only set when interrupted

            // Offset 16: WLINK - Not in waiting queue
            WriteMemory32(addr + 16 * 4, 0);

            // Offset 17-18: Active segments
            WriteMemory32(addr + 17 * 4, currentDomain);  // ACTSEG1
            WriteMemory32(addr + 18 * 4, 0);              // ACTSEG2

            // Offset 19: ACTPRI - Actual priority (same as STATE_PRIO)
            WriteMemory32(addr + 19 * 4, DEFAULT_PRIORITY);

            // Offset 20: BRESLINK - No reserved resources
            WriteMemory32(addr + 20 * 4, 0);

            // Offset 21: RSEGM - No reserved segment
            WriteMemory32(addr + 21 * 4, 0);

            // Offset 22-25: BITMAP words - No segments marked
            WriteMemory32(addr + 22 * 4, 0);
            WriteMemory32(addr + 23 * 4, 0);
            WriteMemory32(addr + 24 * 4, 0);
            WriteMemory32(addr + 25 * 4, 0);

            Logger.Log($"MON 30B [GETRT]: Initialized RT-Description at 0x{RT_DESCRIPTION_ADDR:X8} (domain={currentDomain}, PC=0x{currentPC:X8})", Logger.LogLevel.Debug);
        }
    }
}

#endif
