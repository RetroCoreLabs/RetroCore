//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// The MON-call exit seam (architecture §3.1/§4; consumed in phase M1).
    ///
    /// Sits at CpuND500's EXISTING segment-31 CALLG interception
    /// (HandleIndirectSegmentCall) — CpuND500 has no microcode trap codes 6/7;
    /// MON entry is inline interception, and this sink is the microcode's
    /// TRAP_MONC → CALL_MON path made explicit.
    ///
    /// MODE POLICY (user decision 2026-07-17): when a sink is attached, the
    /// emulated 201-handler SintranEmulation MON layer is DISABLED OUTRIGHT —
    /// real SINTRAN on the ND-100 services the call through the mailbox
    /// (STOPR=1/MOCALL stop → MCHANDLE → MONICO write-back → 3MONCO restart).
    /// The emulated layer survives only for standalone (no ND-100) runs; it must
    /// never silently shadow the real path per call.
    ///
    /// THREADING: called on the CPU's thread, synchronously from the instruction
    /// stream. Returning true parks the CPU (StopMode.WAIT semantics) until a
    /// 3MONCO/3WMONCO restart resumes it.
    /// </summary>
    public interface IMonitorCallSink
    {
        /// <summary>
        /// A CALLG into monitor segment 31 (EQU 37B9+n) was executed.
        /// The implementation builds the MOCALL stop record in the process's own
        /// activation message (saved P at HW 7-8 = N500A slot, STOPR@11B := 1,
        /// NUMPA@12B := argCount, MCNO@13B := monNumber, parameter ADDRESSES at
        /// 0o40+2k and 32-bit VALUES at 0o100+2k — two strided arrays [V]) and
        /// answers it (N5STA := 3), then signals the ND-100.
        /// </summary>
        /// <param name="monNumber">MON call number n (low halfword of the CALLG target NPC).</param>
        /// <param name="argCount">Parameter count (argc ≤ 16 — the microcode's slot limit).</param>
        /// <param name="argAddresses">Effective addresses of the parameters (operand addresses).</param>
        /// <param name="returnAddress">The L register — the microcode does P := L before stopping.</param>
        /// <returns>
        /// true  = call taken to the ND-100; the CPU must park and await restart.
        /// false = not handled (no host attached / shutting down); caller falls back.
        /// </returns>
        bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress);
    }
}
