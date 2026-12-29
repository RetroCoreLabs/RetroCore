//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    // A trap no handler in the process took: the process stops and the servicer is told.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>
        /// The host call stack, trimmed to the frames that name the CPU / servicer path which
        /// translated an address on a parked CPU. Diagnostic only; built once per such trap.
        /// </summary>
        private static string ParkedFaultStack()
        {
            string[] lines = Environment.StackTrace.Split('\n');
            var sb = new System.Text.StringBuilder();
            int kept = 0;
            for (int i = 0; i < lines.Length && kept < 14; i++)
            {
                string l = lines[i].Trim();
                // Skip the frames of this helper and the log-line builder itself.
                if (l.Contains("ParkedFaultStack") || l.Contains("Environment.get_StackTrace") || l.Length == 0)
                    continue;
                int at = l.IndexOf(" in ", StringComparison.Ordinal);
                if (at > 0) l = l.Substring(0, at);   // drop file:line, keep the method
                sb.Append(kept == 0 ? "" : " <- ").Append(l.Replace("at ", ""));
                kept++;
            }
            return sb.ToString();
        }

        /// <summary>
        /// T1: unhandled (no local THA handler) non-ignorable/fatal trap - write
        /// and answer the trap stop record (STOPR=2, TRAPN, saved P). True parks
        /// the CPU (the caller sets WAIT) until a 25B 3TRACO continues it; false
        /// (no active process message) keeps the legacy CPUException halt.
        /// </summary>
        public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
        {
            servicer.WriteCurrentProcess(-1);   // off the CPU before SINTRAN is told

            // The park state AT ENTRY, before anything here (the context save, the answer) has
            // touched it. `before` further down is read after the save and shows WAIT for every
            // genuine instruction fault too, so it cannot say whether the CPU was already parked
            // when the fault was raised. This can.
            StopMode atEntry = cpu.StopMode;
            // Build the hardware-order MMS status word for the trap record
            // (CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS-2026-08-11):
            // STATE bits 31-29 = 100 read / 101 write (read-vs-write is NOT a
            // single WR bit); the low byte is the MMWHERE sub-code + MMINST
            // (bit 6 = PROGRAM) exactly as the MMU latched it - the same
            // encoding the hardware's MMS delivers (NDIX's cx_info word).
            // A non-MMU trap has no latch: mms/psn stay 0 = "not collected".
            uint mms = 0;
            ushort psn = 0;
            if (cpu.MmuFaultWhere != 0)
            {
                mms = (cpu.MmuFaultIsWrite ? 0xA0000000u : 0x80000000u) | cpu.MmuFaultWhere;
                psn = cpu.MmuFaultPsn;
            }
            // PAGE-IN COUPLING (HOOK 2): register the PTE this process is parking on, BEFORE
            // SaveLoadedProcessContextOnStop below - that saves the context via a translating write
            // which can overwrite the MMU's LastPageFaultPteAddress latch. No-op unless the coupling
            // env var is set and the latch holds a real PS_ASI not-present address.
            RegisterPageinWait();
            // Record the CPU's park state around the answer. The domain's first fetch page-faults
            // (correct - demand paging), we report it, and then a SECOND identical fault arrives
            // with NO SINTRAN message between the two. The run loop honours StopMode.WAIT, so
            // something clears it; this says whether it was already gone when the sink ran.
            // MonCallLog rather than Logger.Log - the CPU-level log is filtered out of the test
            // output, so the first version of this diagnostic was written where nobody could
            // read it.
            // The process is parking on this trap - freeze its registers into its own block, with
            // P set to the RESTART address. A page fault (46B) and a protect violation (44B) both
            // mean "this instruction did not complete", so both must resume ON it, not after it.
            //
            // EXCEPT A FAULT RAISED BY THE 26B ANSWER COPY. No instruction is executing then: the
            // copy is the microcode's MSG_CONWR_1 loop, run after the MON-call stop, and P already
            // holds the restart address (P := L at CALL_MON9 004012, past the CALLG). P1 still
            // names the CALLG, so restarting there would make the program issue the monitor call
            // a second time. The record carries P, which is also what the microcode's fault
            // collector writes outside a call (011075B/011076B: DP := P).
            bool raisedByAnswerCopy = _answerCopyInProgress;
            if (raisedByAnswerCopy)
            {
                _answerCopyTrapped = true;
                trappingPc = cpu.regs.PC;
            }
            SaveLoadedProcessContextOnStop("trap stop", retryFaultingInstruction: !raisedByAnswerCopy);

            // ...AND SET THE LIVE P, not just the saved copy.
            //
            // Saving the restart address into the context block is NOT enough, because a restart
            // for the SAME process never reads that block back. The microcode's context switch at
            // 011473B compares the loaded process against the wanted one and, when they match,
            // "if same -> POPRET  save AND load both skipped" - so a 3MONCO/trap restart naming the
            // running process resumes from the LIVE registers. On real hardware P must therefore
            // already hold the restart address at the moment of the park.
            //
            // MEASURED 2026-08-24 from the ND-500 instruction trace, which showed the save was
            // right and the resume was still wrong:
            //   1542142: 0x08000004  call $0x800453A,$0   B[00000000]   <- faulted on its target
            //   1544184: 0x0800000A  w1 := $0x8000004     B[00000000]   <- resumed AFTER the call
            //   1544186: 0x08000010  w1 =: B.0xC          B[00000000]   <- and died here
            // For contrast the SWAPPER's entry at the same address is an INIT, which builds its
            // own frame in one instruction (B[00000000] -> B[08024254]) and so never depended on a
            // CALL surviving a page fault. That is why this defect only ever showed on a domain.
            //
            // Guarded on P1 != 0: a trap that never latched P1 must not restart the process at 0.
            // DIAGNOSTIC SWITCH: set ND500_NO_RESTART_P1=1 to skip this and resume at regs.PC the
            // way the emulator did before 2026-08-24. It exists so this change can be RULED OUT as
            // the cause of a symptom rather than argued about - the LED-FORTRAN run shows the
            // swapper's INIT faulting one byte at a time, and "my fix caused that" and "my fix is
            // innocent" look identical from a single run. Default (unset) is the fix ON.
            bool restartAtP1 = Environment.GetEnvironmentVariable("ND500_NO_RESTART_P1") != "1";
            if (restartAtP1 && !raisedByAnswerCopy && cpu.Registers.P1 != 0 && cpu.regs.PC != cpu.Registers.P1)
            {
                NoteMonCall($"  RESTART-P: PC 0x{cpu.regs.PC:X8} -> P1 0x{cpu.Registers.P1:X8} "
                    + "(retryable fault: re-execute the faulting instruction)");
                cpu.regs.PC = cpu.Registers.P1;
            }

            StopMode before = cpu.StopMode;
            // SNAPSHOT THE FAULT RECORD BEFORE THE ANSWER. AnswerTrapStop writes the trap
            // record through WriteVirtualMemory, and that write TRANSLATES - so it can raise
            // (or, on the inspection path, merely record) a page fault of its own and
            // overwrite LastPageFault. Reading it afterwards made this diagnostic describe a
            // fault caused by the very call it was reporting on: the line printed
            // "addr=0x08000004 ... | MMU page fault at 0x080240B4", two different addresses in
            // one record, and the mismatch was manufactured here rather than observed.
            string faultBefore = cpu.LastPageFault ?? "(no page-fault record)";
            bool took = servicer.AnswerTrapStop(trapNumber, trappingPc, trapAddress, mms, psn);
            string faultAfter = cpu.LastPageFault ?? "(no page-fault record)";
            {
                // LOG THE FAULTING ADDRESS, not just the PC. trapAddress was passed straight
                // into AnswerTrapStop and never printed, so three traps in a row all read
                // "pc=0x08000004" and looked like the same fault repeating - when the PC is
                // simply stale for a fault raised outside instruction execution (the restart
                // write-back path raises one from inside the servicer). The address is what
                // distinguishes them, and the CPU's own reason string says which check refused.
                NoteMonCall(
                    $"  TRAP {System.Convert.ToString(trapNumber, 8)}B pc=0x{trappingPc:X8} "
                    + $"addr=0x{trapAddress:X8} mms=0x{mms:X4} psn={psn} "
                    // WHICH fault does this record describe? Identical reason text on two
                    // traps cannot say, and LastPageFault is never cleared between them.
                    + $"faultSeq={cpu.MmuFaultSeqForDiagnostics} "
                    + $"stopMode before={before} after={cpu.StopMode} took={took}"
                    // WHO RAISED A FAULT ON A PARKED CPU. A trap that arrives with WAIT already set
                    // was not raised by the run loop starting an instruction - it came from a path
                    // that kept translating after the park (the tail of the parking instruction, a
                    // servicer copy, a write-back). MEASURED 2026-09-26 (LED-FORTRAN-A01, B25): 15
                    // read PVs on segment-0 0x04..0x3C right after MON 0B, all with before=WAIT and
                    // P1 still the MON-call instruction - no message in between, so the PC alone
                    // could not name the caller. The host stack can.
                    // MEASURED 2026-09-26 (b25-run2): the stack named the HARNESS - the test's
                    // trap-handler probe read the STU handler's bytes through ReadVirtualMemory32
                    // after MON 0B, vector[28] had read as 0, and the 16 reads at 0x00..0x3C were
                    // each delivered to SINTRAN as a 44B. The probe now reads for inspection.
                    + (atEntry != StopMode.NONE ? $" | RAISED-WHILE-PARKED(stopMode at entry={atEntry}) stack: {ParkedFaultStack()}" : "")
                    // BOTH RECORDS, ALWAYS, EACH LABELLED. This used to print LastPageFault only -
                    // but a PROTECT VIOLATION (trap 44B) records itself in LastProtectionViolation,
                    // so for those traps the line showed a stale PAGE-FAULT record from an earlier,
                    // unrelated fault. MEASURED 2026-08-24: the 44B at pc=0x08000010 printed a
                    // "BEFORE:" describing the page fault at 0x0800453A - a different address, a
                    // different trap, and an operand dump belonging to neither. It read as evidence
                    // about the protect violation and was not.
                    // Selecting the "right" record by trap number would just move the guess; print
                    // both and let the reader see which one is current.
                    // THE CPU'S OWN REASON FOR THIS TRAP, in its own words. A page fault has
                    // PAGEFAULT-REC and a protect violation has PROTECT-REC, but every OTHER
                    // trap - 43B instruction sequence error above all - had no record at all
                    // and printed as a bare number plus a PC. Dozens of instruction handlers
                    // raise 43B; the PC alone cannot say which rule was broken.
                    + $" | TRAP-REASON: {cpu.LastTrapReason}"
                    + $" | {DumpCodeAt(trappingPc)}"
                    + $" | PAGEFAULT-REC: {faultBefore}"
                    + $" | PROTECT-REC: {cpu.LastProtectionViolation ?? "(none)"}"
                    // The registers AT THE TRAP. A zero-capability fault on logical segment 0
                    // (MM_ZEROCAP) means some base register held ~0 where a segment-1 pointer
                    // belonged; without these there is no way to say WHICH, and the operand text
                    // above cannot answer it because it belongs to whichever fault last recorded.
                    + $" | REGS B=0x{cpu.regs.B:X8} R=0x{cpu.regs.R:X8} L=0x{cpu.regs.L:X8}"
                    + $" TOS=0x{cpu.Registers.TOS:X8} I1=0x{cpu.regs.I1:X8} I2=0x{cpu.regs.I2:X8}"
                    + $" I3=0x{cpu.regs.I3:X8} I4=0x{cpu.regs.I4:X8}"
                    // THE LOCALS AT B, AS THE FAULT SAW THEM. Added 2026-09-18 for LINKER-B01 (T1.8):
                    // its clear-loop at 0xB00242E5 keeps ptr in b.0x1C and the loop END in b.0x20,
                    // and read one word past a 2 KB block. Whether END was past the block (the read
                    // is legal and the page should exist) or not (the >= exit test failed) is a
                    // question about b.0x20, which no register holds. Read without faulting
                    // (TryReadInspect); '?' = not mapped.
                    + LocalsAtB(cpu.regs.B)
                    + (faultAfter == faultBefore ? "" : $" | AFTER(answer caused this): {faultAfter}")
                    // THE CAPABILITY TABLE AS IT WAS AT THE FAULT, not at a stage boundary.
                    // MEASURED 2026-08-25 (LED-FORTRAN-A01): the fault record said data
                    // segment 1 had cap=0xC00C -> psn=12 with PST[12] zero, while the
                    // end-of-run dump of the SAME segment said cap=0x8001 -> psn=1. Two
                    // different answers for one segment, and the later dump cannot say what
                    // the fault saw - the domain can be switched out by the time it runs.
                    // The swapper's complaint is specifically "illegal physical segment
                    // NUMBER" (ND-05.017.01 App. A, 22B PAGE_FAULT), so whether psn=12 is a
                    // real table entry or a misread is the whole question, and only a
                    // snapshot taken here can answer it.
                    // Once per run: the table is small (zero entries are skipped) but the
                    // fault repeats, and a per-fault dump would bury the run log.
                    + (_capsDumpedAtFirstFault ? "" : DumpCapsOnce(cpu)));
            }
            return took;
        }
    }
}
