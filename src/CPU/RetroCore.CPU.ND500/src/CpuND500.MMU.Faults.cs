//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    // Page faults and protect violations: noting them, and the address of the trap handler.
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // TRAP HANDLING - Integration with CpuND500.Trap.cs
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Trigger protection violation trap
        /// Calls existing trap system in CpuND500.Trap.cs
        /// </summary>
        /// <summary>
        /// Reason string for the most recent protection violation, including the exact MMU check
        /// that rejected the access. Diagnostic only - the MMU has several distinct reasons to
        /// raise the same trap, and "PROTECT VIOLATION" alone cannot tell them apart.
        /// </summary>
        public string LastProtectionViolation = null;

        /// <summary>
        /// While true, an MMU refusal is RECORDED but not raised: no trap, no exception.
        /// </summary>
        /// <remarks>
        /// For inspection only. A diagnostic that reads guest memory must never trap the run
        /// it is describing - a fault would both corrupt that run and, because fatal traps
        /// throw, abort the caller. Translation still returns 0 on failure, so an inspecting
        /// caller can tell success from refusal, and LastPageFault/LastProtectionViolation
        /// still say why.
        ///
        /// PER THREAD, NOT PER CPU (2026-09-19). This was one instance field. The ND-500 runs on
        /// its own host thread, and the inspecting callers (trap reports, RESTART-line dumps) run
        /// on the ND-100 thread. While an inspection was in flight there, a REAL page fault taken
        /// by the CPU thread saw the flag set, was "recorded, not raised", and FetchVirtualMemory
        /// then raised its information-free PGF (mms=0, psn=0). SINTRAN decodes that as physical
        /// segment 0, answers "Illegal physical segment", stops the swapper, and every domain
        /// after it fails the same way until reboot. Measured: two identical LED-NEW harness
        /// runs, one reached "LED:", one died at its first CALL with exactly that record.
        /// A thread-static flag suppresses only the thread that asked for the inspection.
        /// <see cref="FaultsDuringForeignInspection"/> counts the case that used to be swallowed.
        /// </remarks>
        private bool _suppressMmuFaults
        {
            get => t_suppressMmuFaults;
            set => t_suppressMmuFaults = value;
        }

        [ThreadStatic]
        private static bool t_suppressMmuFaults;

        /// <summary>Inspections currently in flight on ANY thread, for the counter below.</summary>
        private int _inspectionsInFlight;

        /// <summary>
        /// How many MMU faults this CPU raised while ANOTHER thread had an inspection in flight.
        /// Before 2026-09-19 each of these was swallowed by the shared suppress flag. Diagnostic
        /// only; a non-zero value in a run is the proof that the cross-thread case is real.
        /// </summary>
        public int FaultsDuringForeignInspection;

        private void TriggerProtectionViolation(uint address, bool isWrite, string? reason = null)
        {
            string description = isWrite
                ? $"MMU write protection violation at 0x{address:X8}"
                : $"MMU read protection violation at 0x{address:X8}";
            // Report against the TRAPPING P (the instruction that made the access), not
            // regs.PC - which ExecuteDecodedInstruction has already advanced to the NEXT
            // instruction. MEASURED 2026-07-27: the SINTRAN swapper's stop was reported at
            // 0x0800913B when the instruction responsible was the one at 0x08009137, four
            // bytes earlier, which sent the investigation to the wrong instruction entirely.
            // Labelled P1, not P: ND-05.017.01 ch.6 STEP 2 names the trapping P "P1" and reserves
            // "P" for the restart address, and this string used to print the trapping P under the
            // name P - which now that both registers exist would read as the wrong register.
            uint trappingP = _currentInstructionAddress;
            LastProtectionViolation =
                $"{description} P1=0x{trappingP:X8} <- failing instruction (P/regs.PC=0x{regs.PC:X8}) "
                + $"CED=0x{regs.CED:X8} CAD=0x{regs.CAD:X8} reason={reason ?? "(unspecified)"}"
                + $" | operand: {LastOperandAddressing ?? "(none recorded)"} [#{LastOperandSeq} for P=0x{LastOperandForInstruction:X8}{(LastOperandForInstruction == trappingP ? "" : " <== STALE: belongs to a DIFFERENT instruction than this trap, do not pair its numbers with the fault address")}]"
                // BOTH capability halves, for the process that is current RIGHT NOW, read through
                // the same walk the refusal was decided by. Standoff 275: this record reported a
                // DATA write refused with cap=0x000B, which is the value the PROGRAM capability of
                // that segment holds - so "did the walk read the wrong half?" has to be answerable
                // from the record itself. It was not: the only capability dump in the run fired at
                // the END, under whichever process was current then, which was not the faulting
                // one. DumpCapabilityTables already existed and already decodes WRITE/read-only;
                // it just was not attached to the one record that needed it.
                + $" | caps: {DumpCapabilityTables().Replace("\r", "").Replace("\n", " ")}";

            if (_suppressMmuFaults)
            {
                if (t_faultWalk && t_faultWalkKind == FaultWalkNone)
                    t_faultWalkKind = FaultWalkProtect;
                // Inspection: recorded, not raised. The latch is NOT cleared here any more
                // (2026-09-19): SetMmuFault no longer writes it for an inspection, so there is
                // nothing of ours to clear - and clearing it from this thread could wipe the
                // ND-500 thread's real fault before its RaiseTrap read it.
                return;
            }

            // Call existing trap handler (throws CPUException)
            TrapProtectViolation(trappingP, address, description);
        }

        /// <summary>
        /// Trigger page fault trap
        /// Calls existing trap system in CpuND500.Trap.cs
        /// </summary>
        /// <summary>
        /// Reason string for the most recent page fault, including the exact MMU walk step that
        /// failed. Diagnostic counterpart to <see cref="LastProtectionViolation"/>: five different
        /// walk failures raise the same "PAGE FAULT" trap.
        /// </summary>
        public string LastPageFault = null;

        /// <summary>
        /// Decode trail of the most recent RIOM (Read I/O processor Memory): the evaluated source,
        /// destination and count plus each operand's addressing mode and effective address.
        /// Diagnostic only - the live swapper's RIOM transferred to ND-500 address 0 and this is how
        /// we tell an operand-evaluation bug from a genuinely zero descriptor.
        /// </summary>
        public string LastRiomDecode = null;

        private void TriggerPageFault(uint address, string? reason = null)
        {
            string description = $"MMU page fault at 0x{address:X8}";
            // The TRAPPING P, not regs.PC - see the note in TriggerProtectionViolation.
            // P1 naming - see the note in TriggerProtectionViolation.
            uint trappingP = _currentInstructionAddress;
            LastPageFault =
                $"{description} P1=0x{trappingP:X8} <- failing instruction (P/regs.PC=0x{regs.PC:X8}) "
                + $"CED=0x{regs.CED:X8} CAD=0x{regs.CAD:X8} reason={reason ?? "(unspecified)"}"
                + $" | operand: {LastOperandAddressing ?? "(none recorded)"} [#{LastOperandSeq} for P=0x{LastOperandForInstruction:X8}{(LastOperandForInstruction == trappingP ? "" : " <== STALE: belongs to a DIFFERENT instruction than this trap, do not pair its numbers with the fault address")}]";

            if (_suppressMmuFaults)
            {
                if (t_faultWalk && t_faultWalkKind == FaultWalkNone)
                    t_faultWalkKind = FaultWalkPage;
                // Inspection: recorded, not raised. The latch is left alone, for the same
                // reason as in TriggerProtectionViolation.
                return;
            }

            // A real fault on this thread while another thread is inspecting: the case the old
            // shared flag swallowed. Counted, then raised normally.
            if (System.Threading.Volatile.Read(ref _inspectionsInFlight) > 0)
                System.Threading.Interlocked.Increment(ref FaultsDuringForeignInspection);

            // ONE INSTRUCTION MUST RAISE AT MOST ONE PAGE FAULT. [measured 2026-08-25]
            //
            // This engine's fault model does NOT unwind (CpuND500.Trap.cs:430): a non-fatal page
            // fault sets InstructionAborted, the aborted read returns 0, and EXECUTION RUNS ON to
            // the end of the handler method. Every later access in that same instruction therefore
            // re-entered translate, found the same unmapped entry, and raised ANOTHER page fault -
            // RaiseTrap's only early-out is _trapDispatchDepth > 0, which catches a fault DURING
            // dispatch, not a fault after an abort has already been recorded.
            //
            // MEASURED on LED-FORTRAN-A01, the instruction at 0x08000004:
            //     init $0x8001158,$0x1D0,$0x2EE0
            // raised SIXTEEN page faults, all with the same trapping P (P1=0x08000004), walking one
            // byte at a time through its operand structure at B=0x08001158 (1158..1163, then
            // 1168..116B) - one fault per byte of the descriptor. PST[12] read 0x0000 throughout, so
            // nothing was ever mapped and the walk was pure re-faulting, not partial progress.
            // The swapper was handed sixteen separate page-fault messages for ONE instruction before
            // it had any chance to map the page, and gave up with 0o2067.
            //
            // Real hardware stops the instruction at the FIRST fault - that is what makes the fault
            // retryable. Faults 2..N carry no information (same instruction, same missing page) and
            // actively harm, because each one is a message SINTRAN must answer.
            //
            // So: once this instruction is already aborted, RECORD the fault (LastPageFault above is
            // set before this point, so the diagnostic trail keeps every occurrence) but do not RAISE
            // it. The instruction is going to be restarted wholesale from P1.
            //
            // NOTE the sibling: TriggerProtectionViolation has the same shape and is deliberately NOT
            // changed here, to keep this measurable in isolation. If an aborted instruction is later
            // seen raising a storm of 44B protect violations, this is the pattern to copy.
            if (InstructionAborted)
            {
                MmuFaultWhere = 0;
                return;
            }

            // Call existing trap handler (throws CPUException)
            TrapPageFault(trappingP, address, description);
        }

        /// <summary>
        /// Get trap handler address from memory at THA (Trap Handler Area)
        /// Reference: ND-500 Reference Manual Chapter 6.4
        /// Reference: C implementation cpu.c lines 313-319
        ///
        /// THA points to a 64-word (256-byte) Start Address Vector in memory.
        /// Handler address = memory[THA + trapNumber * 4]
        /// If the address is 0, no handler is defined for that trap.
        /// </summary>
        /// <param name="domain">Domain number (0-255)</param>
        /// <param name="trapNumber">Trap number (bit position in Status Register, 0-63)</param>
        /// <returns>Handler address (0 = no handler defined)</returns>
        public uint GetTrapHandlerAddress(byte domain, int trapNumber)
        {
            // Validate parameters
            if (domain >= MAXDOM)
            {
                Logger.Log($"ND-500: GetTrapHandlerAddress: Invalid domain {domain}", Logger.LogLevel.Warning);
                return 0;
            }

            if (trapNumber < 0 || trapNumber >= 64)
            {
                Logger.Log($"ND-500: GetTrapHandlerAddress: Invalid trap number {trapNumber}", Logger.LogLevel.Warning);
                return 0;
            }

            // A ZERO THA IS "NO START ADDRESS VECTOR", NOT "A VECTOR AT ADDRESS 0".
            //
            // MEASURED 2026-08-28, and it is what crashed LINKAGE-LOAD-H02 under real SINTRAN
            // after the program had already printed its banner:
            //     DOUBLE FAULT: PV at PC=0xB001C78D addr=0x00000030 ... raised while fetching the
            //     THA vector for trap 12 (0o14). THA=0x00000000
            // Trap 12 is DZ, an IGNORABLE trap. 0 + 4*12 = 0x30, so the fetch read address 0x30 -
            // which is not a trap vector under any reading, it is the low end of memory.
            //
            // The non-ignorable path in CpuND500.Trap.cs already refuses this: its dispatch is
            // guarded by `regs.THA != 0`. The ignorable path (CheckPendingTraps ->
            // InvokeTrapHandler) has no such guard, and neither does the domain-propagation path.
            // Putting the check HERE fixes all three at once and keeps one rule in one place,
            // rather than three copies that can drift apart - which is how the two unguarded
            // paths came to differ from the guarded one.
            //
            // Returning 0 is not a new behaviour, it is the EXISTING contract: this method's own
            // summary says "If the address is 0, no handler is defined for that trap", and every
            // caller already handles that - the non-ignorable path falls through to the halt, and
            // the ignorable path clears the pending bit and carries on (cpu.c:321-329, "Just
            // return, don't crash!"). The machine also has a defined trap for the case, T_THM
            // (45B, "trap handler missing"), so a missing handler is an expected condition with a
            // name, not an excuse to read wherever THA happens to point.
            //
            // WHY THA CAN BE ZERO - CORRECTED 2026-08-28, and the first answer here was WRONG.
            //
            // This comment used to say we read THA from a slot the microcode never touches, so
            // SINTRAN had never written it. That came from a harness line asserting a ND-5000 fact
            // on every lane. Carving the classic store refuted it: THA is register AL#7, and the
            // context chain both saves it (010411) and restores it (010451), both at ctx+0x58 -
            // the same slot we read - and the vector fetch at 011623 computes DP := AL#7 + trapnum*4.
            //
            // So on the classic lane a zero THA is not a lost value. It means the process really
            // has no trap handler area, which is an ordinary state the machine names: T_THM, trap
            // 45B, "trap handler missing". Reporting "no handler" is the correct answer to it, not
            // a workaround for a loading bug.
            //
            // The ND-5000 is a different machine here, not a different offset: TRAP_EN1 reads the
            // handler table base out of the DIT at displacement 0x36, fresh at dispatch time
            // (raw-decoded, not cited - see TrapEn1_HandlerTableBase_RawDecodeDump), so there is no
            // THA register for a context load to restore at all. Whether our shared loader should
            // keep one on that lane is open, and is NOT what this guard is about.
            if (regs.THA == 0)
            {
                Logger.Log(
                    $"ND-500: GetTrapHandlerAddress: THA is 0, so domain {domain} has no trap "
                    + $"handler vector at all - reporting 'no handler' for trap {trapNumber} "
                    + "rather than reading low memory at 0x"
                    + $"{(uint)(trapNumber * 4):X8}.",
                    Logger.LogLevel.Warning);
                return 0;
            }

            // Calculate handler pointer: THA + trapNumber * 4
            // THA register points to Start Address Vector (64 words = 256 bytes)
            // Each entry is 4 bytes (32-bit address)
            // Reference: C implementation cpu.c line 314:
            //   uint32_t handlerPointer = cpu->THA + (trapNumber * 4);
            uint handlerPointer = regs.THA + (uint)(trapNumber * 4);

            // Read handler address from DATA space memory (big-endian)
            // Reference: C implementation cpu.c lines 316-317:
            //   uint32_t paddr_tha = nd500_mmu_translate(cpu, handlerPointer, 0, 0);
            //   uint32_t handlerAddr = nd500_bus_read32(cpu->machine, paddr_tha);
            uint handlerAddress = ReadVirtualMemory32(handlerPointer);

            Logger.Log($"ND-500: Trap {trapNumber} in domain {domain}: THA=0x{regs.THA:X8}, ptr=0x{handlerPointer:X8} -> handler at 0x{handlerAddress:X8}", Logger.LogLevel.Machine);

            return handlerAddress;
        }
    }
}
