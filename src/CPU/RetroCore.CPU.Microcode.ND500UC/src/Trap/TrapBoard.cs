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
        /// The bits of status register 2 that trap in the word where they come, without a sample point: index scaling error, illegal
        /// instruction code, illegal operand specifier, instruction sequence error, the two failures and the processor fault (5109 sheet 5,
        /// gate 26H, NMI).
        /// </summary>
        private const uint TrapsAtOnce = (uint)(S2TrapStatus.IndexScalingError | S2TrapStatus.IllegalInstructionCode
            | S2TrapStatus.IllegalOperandSpecifier | S2TrapStatus.InstructionSequenceError | S2TrapStatus.InstructionFailure
            | S2TrapStatus.DataFailure | S2TrapStatus.ProcessorFault);

        /// <summary>
        /// The outside requests: input/output, activate, terminate, message and power fail. They are lines, read through status register 2
        /// (5109 sheet 6, 5C), so neither D,S2 nor D,TRAPCLR changes them. Together they are XTRQ, the condition COND,TRAP. The course book
        /// calls bits 4 and 7 "Not used" (NEC-01, 3.17.3); the drawing has the lines, and nothing here drives them.
        /// </summary>
        internal const uint OutsideRequests = (uint)(S2TrapStatus.MicrocodePrivateBit4 | S2TrapStatus.ActivateFromNd100
            | S2TrapStatus.TerminateFromNd100 | S2TrapStatus.NotUsedBit7 | S2TrapStatus.PowerFail);

        /// <summary>
        /// The bits of status register 2 that D,TRAPCLR clears: the two failures (5109 sheet 5, 15G and 10H). The error bits have
        /// their clear input tied off (sheet 4, 28H; sheet 6, 18H), and the microprogram takes them away with D,S2 (011352B, 011367B).
        /// </summary>
        private const uint ClearedByTrapClear = (uint)(S2TrapStatus.InstructionFailure | S2TrapStatus.DataFailure);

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
        /// A trap condition of status register 1 is on and enabled, or there is an outside request, at a sample point.
        /// <para>While a program has the process switch disabled (SOLO) they are held back, until the time-out or the error comes
        /// (5109 sheet 6, gate 17F, TDIS; "ignorable trap conditions are ignored in SOLO-TUTTI sequences", ND-05.009.4, 6.5.4).</para>
        /// </summary>
        private bool TrapAtSample()
        {
            if (!_regs.LastWordSampled
                || ((_regs.S1 & ((_regs.Te & EnabledByTe) | SwitchFaults)) == 0 && (_regs.S2 & OutsideRequests) == 0))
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
            // The trap gate (12F) clocks the flip-flop of the trap (12E), and that flip-flop takes nothing while the latch LTRAP is on. So a
            // condition that is on already does not trap again, and what comes while a trap is latched is lost for the gate. A data
            // failure goes to the latch directly (SETDF into 11E), whatever else is on. The trap switches nothing off:
            // the trap system stays on, and D,TRAPCLR takes the latch away.
            uint now = _regs.TrapOnOff != 0 ? _regs.S2 & TrapsAtOnce : 0;
            uint before = _regs.TrapGateBefore;
            _regs.TrapGateBefore = now;
            bool failure = (now & ~before & (uint)S2TrapStatus.DataFailure) != 0;
            bool gate = now != 0 ? before == 0 : _regs.TrapOnOff != 0 && TrapAtSample();
            if (!_regs.TrapLatched && (failure || gate))
            {
                LatchTrapInformation(now);
                _prefetch.Board.Trapped();
                _regs.TrapLatched = true;
                _regs.TrapForces++;
                _cpu.State.Mpc = CpuND500UC.TrapForcedEntry;
                _cpu.State.JmpmapStalled = false;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Fills the trap information register (22G, 5109 sheet 6), and gives P the clock it still gets in the word that is stopped.
        /// </summary>
        /// <param name="now">The conditions of status register 2 that trap in the word where they come.</param>
        private void LatchTrapInformation(uint now)
        {
            // While the word of a JMPMAP waits for an instruction there is no next word. Else it is the one the sequencer has the address of.
            ref readonly Microword stopped = ref _cpu.Cache.Words[_cpu.State.Mpc];
            bool stoppedAtEop = !_cpu.State.JmpmapStalled && stopped.Prf == Control2.PrfEop;

            // An illegal operand gets to status register 2 one word later than the other conditions (14C and 28H, 5109 sheet 4): the word that is
            // not run here is W, and the stopped one would be the word after it. That word is not known here, so PEOP is left out; the trap routine
            // does not read it for an illegal operand (011071B).
            bool illegalOperand = _prefetch.Board.TrapsNextWord && (now & (uint)S2TrapStatus.IllegalOperandSpecifier) != 0;
            _regs.TrappedAtEop = illegalOperand ? stoppedAtEop : _regs.LastWordHadEop;
            stoppedAtEop &= !illegalOperand;

            TrapInformation bits = TrapInformation.None;
            if (_regs.TrappedAtEop)
            {
                bits |= TrapInformation.EndOfOperation;
            }

            if (_regs.LastRequestWasWrite)
            {
                bits |= TrapInformation.Write;
            }

            if (!_regs.TraceIgnored)
            {
                bits |= TrapInformation.TraceCounts;
            }

            if (_regs.LastRequestWasAlternative)
            {
                bits |= TrapInformation.Alternative;
            }

            if (stoppedAtEop)
            {
                bits |= TrapInformation.StoppedAtEndOfOperation;
            }

            if (_prefetch.Board.LoopEnded)
            {
                bits |= TrapInformation.Loop;
            }

            if ((_regs.S2 & OutsideRequests) == 0)
            {
                bits |= TrapInformation.NoOutsideRequest;
            }

            if (_regs.LastWordHadEop && _regs.PrefetchAskedForData)
            {
                bits |= TrapInformation.AddressTrapIsNext;
            }

            _regs.TrapInf = bits;

            // Inside an instruction P does not move, and the microprogram starts it again at P (011377B). But a stopped word with PRF,EOP
            // still clocks P, unless the trap is one that can be switched off or a data fault on a write (PCINH: gate 12G, 5109 sheet 5).
            bool clockStops = TrapAtSample() || ((now & (uint)S2TrapStatus.DataFailure) != 0 && _regs.LastRequestWasWrite);
            if (stoppedAtEop && !clockStops)
            {
                _prefetch.ClockStoppedEndOfOperation(stopped.SpareBit != 0);
            }
        }

        /// <summary>
        /// D,TRAPCLR (TRQCLR): takes the latch of the trap away and clears the two failures, and a fault of the prefetch that waits (IFLT).
        /// </summary>
        internal void Clear()
        {
            _regs.TrapLatched = false;
            _regs.S2 &= ~ClearedByTrapClear;
            _regs.ProgramPageMissing = false;
        }

        /// <summary>
        /// A program page that the prefetch did not find comes into status register 2 with a PRF,PCONT or a PRF,EOP (5109 sheet 4).
        /// The words between PRF,START and that command run as usual: 002346B clears AM#37 there.
        /// </summary>
        /// <param name="w">The word that runs.</param>
        internal void LatchProgramPageMissing(ref readonly Microword w)
        {
            if (_regs.TrapOnOff == 0)
            {
                // The trap system is off: TCL holds IFLT cleared (gate 11D, 5109 sheet 5).
                _regs.ProgramPageMissing = false;
            }

            if (_regs.ProgramPageMissing && w.Prf is (Control2.PrfPcont or Control2.PrfEop))
            {
                _regs.S2 |= (uint)S2TrapStatus.InstructionFailure;
                _regs.ProgramPageMissing = false;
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
