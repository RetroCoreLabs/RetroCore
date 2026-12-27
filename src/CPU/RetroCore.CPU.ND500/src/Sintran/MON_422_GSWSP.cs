//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System.Diagnostics;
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
        /// GSWSP (GetScratchSegment)
        /// Code 422 (octal) = 274 decimal
        ///
        /// Connects an empty data segment to the user's domain and reserves space
        /// for it on the swap file. The segment is assigned the default name
        /// "SCRATCH-SEGMENT:DSEG".
        ///
        /// Parameters (all INTEGER - 32-bit Word on ND-500):
        ///   [I] SizeInBytes (INTEGER): Segment size in bytes.
        ///   [I] LogSegmentNo (INTEGER): Logical segment number to use.
        ///       Use 0 for system to select first available free segment.
        ///   [O] RetLogSegmentNo (INTEGER): Returns the logical segment number
        ///       actually selected.
        ///
        /// Note: On ND-500, INTEGER = 32-bit Word (W type).
        ///
        /// Implementation: Calls CpuND500.AllocateScratchSegment() to properly
        /// allocate physical memory and setup MMU (PST entry + data capability).
        /// </summary>
        internal MonitorCallResult GSWSP(uint argCount, uint[] argAddresses)
        {
            uint sizeInBytes = 0;
            uint requestedSegment = 0;

            // Read input parameters as 32-bit words (ND-500 INTEGER = W)
            if (argCount >= 1 && argAddresses.Length >= 1)
            {
                sizeInBytes = ReadMemory32(argAddresses[0]);
            }
            if (argCount >= 2 && argAddresses.Length >= 2)
            {
                requestedSegment = ReadMemory32(argAddresses[1]);
            }

            // Get current domain from CPU (CED = Current Executing Domain)
            uint currentDomain = _regs.CED;

            // DEBUG: Debug.WriteLine($"MON 422B [GSWSP / GetScratchSegment] ENTER: size={sizeInBytes}, requested_seg={requestedSegment}, domain={currentDomain}");

            // Allocate the scratch segment with proper MMU setup
            bool success = _cpu.AllocateScratchSegment(
                currentDomain,
                sizeInBytes,
                requestedSegment,
                out uint assignedSegment);


            if (!success)
            {
                // DEBUG: Debug.WriteLine($"MON 422B [GSWSP / GetScratchSegment]: size={sizeInBytes}, requested_seg={requestedSegment}, domain={currentDomain} -> FAILED");
                Logger.Log($"MON 422B [GSWSP / GetScratchSegment]: Size={sizeInBytes}, RequestedSeg={requestedSegment}, Domain={currentDomain} -> Error: Allocation failed", Logger.LogLevel.Machine);
                // K=1 indicates error
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Write output parameter as 32-bit word (ND-500 INTEGER = W)
            if (argCount >= 3 && argAddresses.Length >= 3)
            {
                WriteMemory32(argAddresses[2], assignedSegment);
            }

            // DEBUG: Debug.WriteLine($"MON 422B [GSWSP / GetScratchSegment]: size={sizeInBytes}, requested_seg={requestedSegment} -> assigned_seg={assignedSegment}, domain={currentDomain}");
            Logger.Log($"MON 422B [GSWSP / GetScratchSegment]: Size={sizeInBytes}, RequestedSeg={requestedSegment} -> AssignedSeg={assignedSegment}, Domain={currentDomain}", Logger.LogLevel.Machine);

            // K=0 indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
