//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// The trap-stop seam (architecture §3.1/§6; consumed in phase T1).
    ///
    /// Sits in CpuND500.RaiseTrap BETWEEN "local handler found" (the existing
    /// THA/PCB InvokeTrapHandler — keep first; it IS the microcode's TRAP_ENT
    /// local-DIT-handler path) and the legacy throw of CPUException.
    ///
    /// The implementation reproduces the microcode's TRAP_GENx stop: STOPR@11B
    /// := 2, TRAPN@16B := trap number (page fault = 46B), status/P words at
    /// 12B/14B, trap record at 17B-30B, then answers the process's own
    /// activation message with N5STA := 3 or 4 (4 when no process was running —
    /// SINTRAN's DECOERRMESS discriminates on TRAPN+MICFU, carver R9).
    ///
    /// THREADING: called on the CPU's thread. Returning true parks the CPU.
    /// </summary>
    public interface ITrapSink
    {
        /// <summary>
        /// A trap was raised and no local (THA/DIT) handler consumed it.
        /// </summary>
        /// <param name="trapNumber">
        /// The ND-500 trap number (TRAPN vocabulary, octal 0..53B; 46B = page
        /// fault → SINTRAN routes to the swapper). Passed as the raw number, not
        /// the emulator's TrapCondition enum, so the seam is stable across both
        /// repos' type layouts; the M/T phases own the TrapCondition→TRAPN table
        /// (shipped partial by design — unmapped traps answer 5ERANSWER + log).
        /// </param>
        /// <param name="trappingPc">P at the trapping instruction.</param>
        /// <param name="trapAddress">Fault address / trap parameter (page-fault address etc.).</param>
        /// <returns>
        /// true  = trap consumed as a stop-to-ND-100 (CPU parks);
        /// false = not handled — caller keeps the legacy CPUException throw.
        /// </returns>
        bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress);
    }
}
