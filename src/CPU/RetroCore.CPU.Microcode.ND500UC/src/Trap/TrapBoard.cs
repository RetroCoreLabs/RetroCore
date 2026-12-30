//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using static RetroCore.CPU.Microcode.ND500UC.BusSelect;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The trap board: takes the trap entry when a status bit asks for it, and keeps the status of the running program
    /// (the ST and K commands of the microword).
    /// </summary>
    internal sealed class TrapBoard
    {
        private readonly CpuND500UC _cpu;
        private readonly Registers _regs;
        private readonly Prefetch500 _prefetch;

        internal TrapBoard(CpuND500UC cpu)
        {
            _cpu = cpu;
            _regs = cpu.Regs;
            _prefetch = cpu.Prefetch;
        }

        /// <summary>
        /// S2 bits that FORCE the trap entry when TRAPONOFF is armed: everything
        /// EXCEPT bit 5 (activate), bit 6 (terminate) and bit 10 (power fail) -
        /// those three are POLLED events (the IDLE dispatch 011014-011021 and the
        /// run-time re-polls 011415/011475 read them with COND,TRAP / AND-masks;
        /// forcing them would make those carved poll structures dead code).
        /// <para>PARTLY DOCUMENTED (checked 2026-09-28, plan item 6.6). The mask excludes
        /// FIVE bits, and two of them are excluded on the manual's authority rather than by
        /// inference: <b>NEC-01 §3.17.3 lists S2 bit 4 and bit 7 as "Not used"</b>, so there is
        /// nothing there to force. The remaining three - 5 activate, 6 terminate, 10 power fail -
        /// are the polled events, and the argument for them is the carved poll structures
        /// themselves: forcing them would make 011014-011021 and the re-polls at 011415/011475
        /// dead code. That is the same elimination shape used for the SAVA group clear (6.4).</para>
        /// <para>So what is actually INFERRED is narrower than "the split": it is that the three
        /// polled bits do not ALSO force. Only bit 1 (illegal instruction, set by the real entry
        /// 000453) is exercised - any other forced bit walks a sorter arm that surfaces its own
        /// NotImplementedException if uncarved.</para>
        /// </summary>
        /// <para>Bits 4 and 7 are "Not used" in NEC-01 3.17.3 and must not force
        /// either (2026-09-06). The microcode uses bit 4 itself: the trap writer
        /// plants the one-hot of the pending trap number in AL#16 (011636B), the
        /// resume path restores it into S2 (011374B `S2 := AL#16`) and reads it
        /// straight back (011375B <c>AL#16 AND BM#4</c>) to decide 011377B's restart.
        /// Forcing on it sent the CPU to the sorter with no recognised cause and
        /// into the 007744B dead park - LINKER-B01, CAT-CAT5 and the linkage
        /// loader's "ND-500 timeout". Pinned by EnttFaultRestartTests.</para>
        private const uint S2ForcingMask = 0xFFFu & ~((1u << 4) | (1u << 5) | (1u << 6) | (1u << 7) | (1u << 10));

        /// <summary>
        /// Bits 9 to 29 of status register 1: each traps when the same bit of the trap enable register is on
        /// (5109 sheet 5, gates 28E to 30D; NEC-01, 3.17.2).
        /// </summary>
        private const uint EnabledByTe = 0x3FFFFE00;

        /// <summary>
        /// Bits 30 and 31, the time-out and the error of a disabled process switch. They have no enable bit (5109 sheet 5, gate 27E).
        /// </summary>
        private const uint SwitchFaults = 0xC0000000;

        /// <summary>
        /// A trap condition of status register 1 is on and enabled, at a sample point.
        /// <para>While a program has the process switch disabled (SOLO) they are held back, until the time-out or the error comes
        /// (5109 sheet 6, gate 17F, TDIS; "ignorable trap conditions are ignored in SOLO-TUTTI sequences", ND-05.009.4, 6.5.4).</para>
        /// </summary>
        private bool EnabledTrapAtSample()
        {
            if (!_regs.LastWordSampled || (_regs.S1 & ((_regs.Te & EnabledByTe) | SwitchFaults)) == 0)
            {
                return false;
            }

            bool heldBack = (_regs.S1 & (uint)S1Status.ProcessSwitchDisable) != 0 && (_regs.S1 & SwitchFaults) == 0;
            return !heldBack;
        }

        /// <summary>
        /// Looks at the trap conditions before a microword and goes to the trap entry when one of them forces it.
        /// </summary>
        /// <returns>True when the trap entry is the next word.</returns>
        internal bool Sample()
        {
            // ----- 5010 trap force (milestone 5). With the trap system armed
            // (TRAPONOFF != 0) and a FORCING S2 bit pending, the special-entry
            // PROM overrides the next control-store address with the trap entry
            // (000627B -> the sorter 011022). Taking the trap DISARMS the system
            // (one-shot; INFERRED) - which is exactly why the microcode re-arms
            // it explicitly: 011402 (TRAPONOFF := 1) is called both on the
            // start-path re-entry (011342's chain, before JMPMAP) and at the end
            // of the trap writer (011327), and the IDLE head re-arms every spin.
            // Without the disarm, the sorter itself (S2 still set until the
            // TRAPCLR at 011232) would re-force in an endless loop. -----
            bool enabledTrap = EnabledTrapAtSample();
            if (_regs.TrapOnOff != 0 && (enabledTrap || (_regs.S2 & S2ForcingMask) != 0))
            {
                // ── Milestone 9: DEFER a pure INSTRUCTION-failure force (S2
                // bit 8 alone) while the faulted decode's own microwords are
                // still running. The real prefetch fetch is ASYNCHRONOUS: the
                // words between PRF,START and the dependent JMPMAP execute
                // normally (CALL's 002346B zeroes the AM#37 interlock there -
                // the MON-call detection at 002356B requires it), and the
                // JMPMAP then STALLS on the missing map output until the trap
                // takes over (the stall latch below). Any other forcing bit
                // (data failure, illegal instruction...) forces immediately -
                // the milestone-5/6 behavior, unchanged. ──
                bool deferInstrFault = !enabledTrap && (_regs.S2 & S2ForcingMask) == (1u << 8)
                    && _prefetch.DecodeFaulted && !_cpu.State.JmpmapStalled;
                if (!deferInstrFault)
                {
                    // ── Milestone 10: MID-BODY fault restart - roll P back to
                    // the instruction START. The TSB-miss walk ends in a FULL
                    // instruction restart (walk tail -> 011370 -> 011377
                    // `DP := P` -> PRF,START re-decode), and P must then hold
                    // the FAULTED instruction's start - but the entry-word /
                    // preamble PRF,PCONTs have already advanced P past the
                    // consumed operands (CALL's 002345B A,P return-address
                    // capture pins that P DOES advance mid-instruction). The
                    // swapper's INIT was the first mid-body fault ever
                    // executed: its frame write missed the TSB with P already
                    // past the whole instruction, and the restart re-decoded
                    // the NEXT instruction with a half-built frame. INFERRED:
                    // the real 5018 restores P from its instruction-start
                    // latch when the MM failure traps; rollback only on the
                    // MM-failure bits (8/9) - stop-class traps keep the
                    // milestone-5 behavior (their writers position P
                    // themselves, e.g. the MOCALL 010527B AD,PC). ──
                    // The guard is BodyInFlight, not HasInstruction: ENTT's
                    // 011666B PRF,CLEAR drops HasInstruction while its frame
                    // build is still writing, and the fault at 011673B then
                    // skipped this rollback, resuming cpu-stat's handler PAST
                    // its ENTT (2026-09-05, EnttFaultRestartTests).
                    // EXPERIMENT 2026-09-05: every trap forced from inside an
                    // instruction body, not only MM failures. cpu-stat's STO
                    // inside GETB reached the same restart chooser (011075B/
                    // 011076B -> P) with P already past GETB, so RETT resumed
                    // after GETB and it was never retried. Judged by the sweep.
                    // The trapped word is the one that just ran, or, for an illegal operand, the one
                    // that is not run now.
                    _regs.TrappedAtEop = _prefetch.Board.TrapsNextWord
                        ? _cpu.Cache.Words[_cpu.State.Mpc].Prf == Control2.PrfEop
                        : _regs.LastWordHadEop;
                    _prefetch.Board.Trapped();
                    if (_prefetch.HasInstruction || _prefetch.BodyInFlight)
                    {
                        // ── ROLLBACK PROBE (2026-08-23). MEASURED in
                        // m-run.txt: at CS 011400B (`DP := P; PRF,START`, the
                        // full-instruction restart) a fetch fault at
                        // 0x08000952 moved P from 0x08000951 to 0xF80000FF -
                        // a segment-31 monitor-call address belonging to the
                        // PREVIOUS process, from before a context switch. P
                        // landing in segment 31 with no CALL having run means
                        // AM#37 is still -1, so the capability gate at
                        // 002357B takes the ISE arm (002353B) and SINTRAN
                        // reports TRAP HANDLER MISSING. This records WHICH of
                        // InstructionStart / the re-parse anchor supplied the
                        // stale value; it writes into the uncapped load log,
                        // so there is no ring to fill and no cap to hit.
                        // Prefer the re-parse resume latch: the re-parse arm
                        // of PRF,START never decodes, so InstructionStart can
                        // still belong to another process. See
                        // Prefetch500.ReparseResumeStart for the measurement.
                        // FaultRestartStart differs from InstructionStart only
                        // inside a locally invoked trap handler's ENTT, where
                        // it still names the instruction that trapped (see the
                        // field's remarks).
                        uint rollbackTo = _prefetch.ReparseResumeStart != 0
                            ? _prefetch.ReparseResumeStart
                            : (_prefetch.FaultRestartStart != 0 ? _prefetch.FaultRestartStart : _prefetch.InstructionStart);
                        if (rollbackTo != _regs.P)
                        {
                            _cpu.LoadLogEvent(
                                $"ROLLBACK P 0x{_regs.P:X8} -> 0x{rollbackTo:X8}"
                                + $" reparseResume=0x{_prefetch.ReparseResumeStart:X8}"
                                + $" instrStart=0x{_prefetch.InstructionStart:X8}"
                                + $" S2=0x{_regs.S2:X} CS={Convert.ToString(_cpu.State.Mpc, 8)}B"
                                + $" lastStartDp=0x{_prefetch.LastStartDp:X8}"
                                + $" prevStart=0x{_prefetch.PreviousInstructionStart:X8}"
                                + $" decodeFault={_prefetch.DecodeFaulted}");
                        }
                        _regs.P = rollbackTo;
                        _regs.NpcLatch = rollbackTo;
                        // (Milestone 14: the milestone-12 MarkRestartPending
                        // guard is retired - PRF,CLEAR no longer moves P, so
                        // nothing can undo this rollback before the re-decode.)
                    }
                    _regs.TrapOnOff = 0;
                    _regs.TrapForces++;
                    _cpu.State.Mpc = CpuND500UC.TrapForcedEntry;
                    _cpu.State.JmpmapStalled = false;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Puts P back to the start of the instruction at the trap entry word.
        /// </summary>
        internal void PutBackProgramCounter(int address)
        {
            // ── TRAP FORCED FROM INSIDE A BODY (000627B = 0x197). The microcode
            // raises its own traps with a plain `JMP 627` (STO at 002636B, ISE
            // at 002353B, ...), so they never pass the MM-failure rollback above.
            // On the hardware P is not moved by operand consumption; only AD,PC
            // moves it. So a trap raised before this instruction's AD,PC must
            // present the instruction START as P - that is what the sorter's
            // restart chooser (011075B/011076B -> P) and the trap prelude
            // (011243B `A,P` -> ctx[240B]) read, and what RETT resumes at.
            // Measured 2026-09-05: cpu-stat's STO inside GETB recorded GETB+3,
            // RETT resumed after GETB, GETB was never retried and the program
            // used a stale W1. The prefetch pointer (NpcLatch) is left alone so a
            // later AD,PC (the MOCALL writer 010527B) still lands after the
            // instruction. INFERRED from 011735B/002344B/007530B; judged by the
            // boot.
            if (address == 0x197 && _prefetch.BodyInFlight && !_prefetch.AdPcSeen
                && _prefetch.FaultRestartStart != 0 && _regs.P != _prefetch.FaultRestartStart)
            {
                _cpu.LoadLogEvent($"ROLLBACK-TRAP P 0x{_regs.P:X8} -> 0x{_prefetch.FaultRestartStart:X8}"
                    + $" instrStart=0x{_prefetch.InstructionStart:X8} S1=0x{_regs.S1:X8} S2=0x{_regs.S2:X}");
                _regs.P = _prefetch.FaultRestartStart;
            }
        }

        /// <summary>
        /// The status commands: ST,SAVA, ST,SAVAC and ST,SAVF, and the K flag.
        /// </summary>
        internal void SaveStatus(ref readonly Microword w, bool preAluMZro, int address)
        {
            // ----- Main-status save (REAL since milestone 3a). ST,SAVA moves the
            // ALU micro flags into the S1 data-status bits Z=5/C=6/S=7/O=9
            // (ND-05.009.4 §6.5.1) and clears the rest of the data-status group
            // ("all data status bits not mentioned are reset").
            //
            // ── THE GROUP CLEAR IS NO LONGER INFERRED (2026-09-28, plan item 6.4). It used
            // to say "INFERRED that the SAVA hardware does the group clear; flag if
            // contradicted". Settled by elimination, from a census of ALL 369 words that
            // write D,S1 in CONT-STORE-10611 - not a sample:
            //     ALU,OR 140   ALU,ANDCB 134   ALU,AND 37   ALU,ADIR 12   ANDCA 2   BDIR 1
            // and the B operand is a one-hot BM#n in every OR/ANDCB case. So every microcode
            // touch of S1 is a SINGLE-BIT set or clear (plus twelve whole-value ADIR restores
            // on the context path). NOTHING ands S1 against a composite data-status mask.
            // The macro-level rule is documented and must hold, and the microcode demonstrably
            // does not implement it - so the SAVA strobe does. Same argument shape as the
            // UNLOCK finding in 3D.2, reaching the opposite, affirmative conclusion.
            // The STCTL bits OVERLAY the composite selection (Appendix A rows
            // 704-707): STCTL=0 -> ST,SAVA, 1 -> ST,SAVAC "SAVE COMPARE STATUS",
            // 2 -> ST,SAVF (float), 3 -> ST,SAVB (BCD). The 3c oracle pinned
            // SAVAC: the COMP/TEST entries 000023B/000034B/001130B (printed
            // "K,ONE ... ST,SAVA" by the disassembler - the K,ONE token IS the
            // SAVAC overlay, not a K write) save the TRUE-COMPARISON sign
            // S := MSgn XOR MOvfl (signed order stays right across overflow -
            // same rule the ND5000 B30 ST,SAVC adjudication fixed 2026-07-27),
            // C := MCry (the no-borrow carry), Z := MZro, and O + the rest of
            // the data-status group reset (COMP's manual row lists Z, S, C
            // only). Matches the functional Comp (S = signBit ^ overflow). -----
            if (w.StSava != 0)
            {
                _regs.StatusSaves++;
                switch (w.StCtl)
                {
                    case 0:                     // ST,SAVA - raw ALU status
                    {
                        uint s1 = _regs.S1 & ~Registers.S1DataStatusMask;
                        if (_cpu.State.MZro)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (_cpu.State.MCry)
                        {
                            s1 |= Registers.S1Carry;
                        }
                        if (_cpu.State.MSgn)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        if (_cpu.State.MOvfl)
                        {
                            s1 |= Registers.S1Overflow;
                        }
                        _regs.S1 = s1;
                        break;
                    }
                    case 1:                     // ST,SAVAC - compare status
                    {
                        uint s1 = _regs.S1 & ~Registers.S1DataStatusMask;
                        if (_cpu.State.MZro)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (_cpu.State.MCry)
                        {
                            s1 |= Registers.S1Carry;
                        }
                        if (_cpu.State.MSgn ^ _cpu.State.MOvfl)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        _regs.S1 = s1;           // O stays reset (not mentioned)
                        break;
                    }
                    case 2:                     // ST,SAVF - floating status (milestone 7)
                    {
                        // "SAVE FLOATING STATUS" (Appendix A row 707; the
                        // disassembler prints the overlay as "K,ZRO + ST,SAVA").
                        // Shape per the ND-5000 STATUS-6 handler precedent
                        // (survey §1.1): Z = float result zero, S = negative,
                        // C := 0 ALWAYS, O = float overflow. The sticky FU/FO
                        // trap-condition homes (S1 bits 13/14, same as the
                        // functional Registers) are written from the unit's
                        // under/overflow latches - INFERRED (the classic SAVF
                        // manual row was not read off a listing; the oracle
                        // pins Z/C/S/O against the functional CpuND500).
                        uint s1 = _regs.S1 & ~Registers.S1DataStatusMask;
                        if (_regs.Fpu.FZ)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (_regs.Fpu.FS)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        if (_regs.Fpu.FO)
                        {
                            s1 |= Registers.S1Overflow | (1u << 14);    // O + sticky FO
                        }
                        if (_regs.Fpu.FU)
                        {
                            s1 |= 1u << 13;                             // sticky FU
                        }
                        _regs.S1 = s1;           // C := 0 always
                        break;
                    }
                    default:                    // ST,SAVB - BCD status
                        throw new NotImplementedException(
                            $"ST,SAVB (BCD status save) at CS {Convert.ToString(address, 8)}B: the BCD unit's status is not modeled yet");
                }
            }
            else if (w.StCtl != 0)
            {
                // K lives in S1 bit 8 (milestone 7, PINNED - see Registers.S1K):
                // the STCTL latch write and the microcode's own ALU BM#10 -> S1
                // writes (000334/000335 etc.) are two ports onto the SAME bit,
                // and the context save/restore tables round-trip it via the S1
                // slot for free.
                switch (w.StCtl)
                {
                    case 1:                     // K,ONE (SETK entry 000454)
                        _regs.S1 |= Registers.S1K;
                        break;
                    case 2:                     // K,ZRO (CLRK entry 000455)
                        _regs.S1 &= ~Registers.S1K;
                        break;
                    default:                    // K,1IFZ - K := micro zero
                        // ── Milestone 11: K,1IFZ tests the PREVIOUS word's Z -
                        // the same one-word-delayed stage as plain C,SEQ (guide
                        // §9.2). Pinned by the SMOVE dest-full exit: 005123B
                        // `C,SEQ JMP F,NEXT K,1IFZ 5226` carries no ALU spec of
                        // its own, and K must become 1 exactly when the PREVIOUS
                        // word 005122B's `AM#31 - X#1` was zero (destination
                        // full -> K=1, ND-05.009.4 §14.2 terminating conditions;
                        // the golden dest-full vectors carry st bit 8). With
                        // same-word flags the bare word's default ALU (fn 0 =
                        // A-1) garbles Z. INFERRED timing - if a path ever needs
                        // same-word Z (the BCD block 001022B+ pairs K,1IFZ WITH
                        // a real AND extract), re-adjudicate. ──
                        //
                        // 2026-12-30: PROVEN on the trap board drawing, 5109 sheets 3 and 6.
                        // SETKIFZ sets K when the zero flag, latched when this word was
                        // loaded, is on. It never clears K: only CLRK does. The manual agrees,
                        // "descriptor addressing may set but never clear the K flag"
                        // (ND-05.009.4, 6.5.1). SETKIFZ also resets descriptor range.
                        if (preAluMZro)
                        {
                            _regs.S1 |= Registers.S1K;
                        }

                        _regs.S1 &= ~Registers.S1DescriptorRange;
                        break;
                }
            }
        }
    }
}
