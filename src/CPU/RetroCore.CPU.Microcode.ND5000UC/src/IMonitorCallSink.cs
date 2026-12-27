//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The MON-call exit seam for the microword ND-5000 CPU.
    ///
    /// A macro CALL/CALLG whose target is segment 31 (0xF8000000 | (37B9 + n)) is a SINTRAN
    /// monitor call. On the ND-5000 it is NOT executed as a normal jump: the CPU captures the
    /// call (MON number + parameter addresses + resume point), sets P := L, and hands the call
    /// to SINTRAN on the ND-100 through the mailbox (a MOCALL stop record answered with N5STA := 3,
    /// then a 3MONCO/3WMONCO restart resumes the process). That transport lives in the octobus/
    /// mailbox lane; this interface is the seam the CPU calls out through.
    ///
    /// This mirrors the functional CpuND500's Emulated.HW ...Servicer.IMonitorCallSink. It is a
    /// PARALLEL contract, not a reuse: the ND5000 nuget assembly is lower-level and does not (and
    /// must not) reference Emulated.HW, so the seam is redeclared here. The two are behaviourally
    /// the same exit point so a single transport implementation can satisfy both.
    ///
    /// THREADING: invoked synchronously on the CPU's stepping thread, from the instruction stream.
    /// Returning true means the call was taken to the ND-100 and the CPU parks (State.Stopped) until
    /// a restart resumes it; false means no host is attached / it is shutting down and the CPU
    /// caller falls back (an honest halt for a standalone run with no ND-100). [MON-call seam 2026-07-24]
    /// </summary>
    public interface IMonitorCallSink
    {
        /// <summary>
        /// A segment-31 CALL (SINTRAN MON call, EQU 37B9 + n) was executed. The implementation
        /// builds the MOCALL stop record in the process's activation message and signals the ND-100.
        /// </summary>
        /// <param name="monNumber">MON call number n (the low bits of the segment-31 target address).</param>
        /// <param name="argCount">Parameter count (the CALL's argument count).</param>
        /// <param name="argAddresses">Effective addresses of the parameters (the ND-500 passes addresses).</param>
        /// <param name="returnAddress">The resume point = the L register (the microcode does P := L before parking).</param>
        /// <returns>
        /// true  = taken to the ND-100; the CPU parks and awaits a restart.
        /// false = not handled (no host attached / shutting down); the CPU caller falls back.
        /// </returns>
        bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress);
    }
}
