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
        /// IBRISZ
        /// Code 313 (octal) = 203 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about an input buffer. The current number of bytes in it, and the number of bytes u
        ///
        /// Input Parameters:
        ///   logicaldevicenumber - See appendix B.
        ///   numberofbytesinthebuffer - 
        ///   numberofbytesbeforebreak - (zero if no break character in the buffer).
        ///   standardErrorCode - See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        /// <remarks>
        /// <para>
        /// Implemented against the carved contract (mon-analysis/313B-InBufferState): arg0 is the
        /// logical device number, and the call returns NoInBuffer (characters currently held in the
        /// terminal input ring) and NoUntilBreak (characters before the next break, 0 if there is
        /// no break character in the buffer). Here the "terminal input ring" is our queued console
        /// input.
        /// </para>
        /// <para>
        /// The ND LINKER calls IBRISZ(device=1, &amp;NoInBuffer) (2-arg form) at startup to poll
        /// whether a command is waiting, and reads its input-buffer length from W1 after the CALLG
        /// (linker-b01.dom 0xB004DA8F -&gt; W1 =: b.68 -&gt; used as the command-line length).
        /// Without the explicit W1 the linker keeps the leftover CALLG target address
        /// (0xF80000CB) and its command parser walks off the end and traps.
        /// </para>
        /// <para>
        /// Device/break accounting is MODELLED, not byte-exact - the worker link is uncarved.
        /// Ported from nd500x ndmonlib mon_313B_InBufferState.c.
        /// </para>
        /// </remarks>
        internal MonitorCallResult IBRISZ(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint deviceNumber = (argCount > 0 && argAddresses != null && argAddresses.Length > 0)
                ? ReadMemory32(argAddresses[0])
                : 0; // See appendix B.

            uint remaining = _consoleIO != null ? (uint)_consoleIO.InputRemaining : 0;

            // arg1 = NoInBuffer (present in both the 2- and 3-arg forms)
            if (argCount >= 2 && argAddresses != null && argAddresses.Length >= 2)
            {
                WriteMemory32(argAddresses[1], remaining);
            }

            // arg2 = NoUntilBreak (3-arg form). Per the carved manual contract (ND-860228 lines
            // 14054-14056): "Number of bytes before break (zero if no break character in the
            // buffer)." NOT the same as NoInBuffer - a buffer with no CR yet must report 0.
            if (argCount >= 3 && argAddresses != null && argAddresses.Length >= 3)
            {
                uint untilBreak = _consoleIO != null ? (uint)_consoleIO.InputUntilBreak : 0;
                WriteMemory32(argAddresses[2], untilBreak);
            }

            // Also return the count in W1 - see the remarks: the linker reads its command-line
            // length from here.
            _regs.I1 = remaining;

            Logger.Log($"MON 313B [IBRISZ / InBufferState]: DeviceNo={deviceNumber} -> NoInBuffer={remaining} (args={argCount}, W1={remaining})", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
