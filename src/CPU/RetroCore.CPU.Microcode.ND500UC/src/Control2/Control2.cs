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
    /// Control 2: the wait field with the transfer to the ND-100 side, and the decoding of the prefetch command.
    /// </summary>
    internal sealed class Control2
    {
        private readonly CpuND500UC _cpu;
        private readonly Registers _regs;
        private readonly Prefetch500 _prefetch;

        internal Control2(CpuND500UC cpu)
        {
            _cpu = cpu;
            _regs = cpu.Regs;
            _prefetch = cpu.Prefetch;
        }

        // ----- WAIT field codes (bits 57-55; Appendix A W,* rows: raw halfword
        // values 200B/400B/600B/1000B... >> 7 give 1..7) -----
        internal const int WaitXd = 1;               // W,XD    - XD bus
        internal const int WaitIo = 2;               // W,IO    - strobe the 5015 TAG-OUT transaction
        internal const int WaitExt = 3;              // W,EXT   - external arithmetic unit

        // ----- PRF field codes (bits 63-60; Appendix A PRF,* rows: raw CS3
        // values 010000B..170000B >> 12 give 1..15) -----
        internal const int PrfEop = 1;               // PRF,EOP   - end of operation (ISAMP + PCONT)
        internal const int PrfCeopT = 2;             // PRF,CEOPT - end of operation, branch if condition TRUE
        internal const int PrfFopc = 3;              // PRF,FOPC  - fetch opcode (cc)
        internal const int PrfFadc = 4;              // PRF,FADC  - fetch general operand
        internal const int PrfFarg = 5;              // PRF,FARG  - fetch argument (cc)
        internal const int PrfStart = 6;             // PRF,START - start prefetch
        internal const int PrfPcont = 7;             // PRF,PCONT - next step in prefetch
        internal const int PrfAcont = 8;             // PRF,ACONT - address arithmetic continue (cc)
        internal const int PrfClear = 9;             // PRF,CLEAR - clear prefetch
        internal const int PrfCeopF = 10;            // PRF,CEOPF - end of operation, branch if condition FALSE
        internal const int PrfFopr = 13;             // PRF,FOPR  - fetch operand (cc)
        internal const int PrfWfin = 14;             // PRF,WFIN  - wait for previous prefetch finished
        internal const int PrfIsamp = 15;            // PRF,ISAMP - interrupt sample

        /// <summary>
        /// The wait field. W,IO sends the transfer to the ND-100 side. W,XD has held the clock before the word (<see cref="CpuND500UC.StartPulse"/>).
        /// </summary>
        internal void Wait(ref readonly Microword w, int address)
        {
            // ----- WAIT field. W,IO is REAL since milestone 2: it strobes the
            // pending 5015 TAG-OUT transaction (the D,TAG / W,IO / IODIN-IODOUT
            // idiom of the interface library 007540-007564 - one strobe word,
            // 007564 "POPRET W,IO", serves every access). The waits for memory and for
            // the arithmetic find the answer there already (see Clock). -----
            if (w.Wait != 0)
            {
                _regs.WaitOps++;
                if (w.Wait == WaitIo)
                {
                    StrobeIo(address);
                }
            }
        }

        /// <summary>
        /// The prefetch command of the microword.
        /// </summary>
        internal void PrefetchCommand(ref readonly Microword w, bool condCurrent, int address)
        {
            // ----- PRF prefetch command (REAL since milestone 3a for the codes
            // the executed paths use). It runs BEFORE the
            // sequencer so a same-word `JMPMAP PRF,EOP` dispatches the NEXT
            // instruction's map entry. -----
            if (w.Prf != 0)
            {
                _regs.PrefetchOps++;
                switch (w.Prf)
                {
                    case PrfEop:
                        _prefetch.Memory = _cpu.Memory;
                        // Milestone 14: the word's SPAREBIT (bit 142) selects
                        // the advance-past-fresh-decode EOP flavor (the
                        // 002325B/002666B out-of-line exit terminators vs the
                        // in-place 002221B) - INFERRED item 83, see
                        // Prefetch500.EndOfOperation.
                        // EOP is an interrupt sample too (5107 sheet 3, 19A), and that clears the
                        // index counters: see CpuND500UC.Tick.
                        _prefetch.EndOfOperation(address, w.SpareBit != 0);
                        break;
                    case PrfCeopT:
                    case PrfCeopF:
                        // The selection may be in this word (000270B), but the result tested is that of
                        // the word before, as for C,ALU and CSAVE (guide 9.3, 9.5). 002237B and 002240B
                        // only make a one or a zero for the CEOPT in 002234B, whose own result is
                        // -1; 002331B does the same for 002332B, where the step of the loop passes.
                        _prefetch.ConditionalEndOfOperation(condCurrent, w.Prf == PrfCeopT, address);
                        break;
                    case PrfStart:
                        _prefetch.Memory = _cpu.Memory;
                        _prefetch.Start(address);
                        break;
                    case PrfClear:
                        _prefetch.Clear();
                        break;
                    case PrfPcont:
                        // PCONT = "next step in prefetch" - REAL since milestone 8:
                        // advances P past one more consumed operand (CALL's
                        // return-address capture depends on it), or fetches the
                        // next CALL argument while the walk is armed (the ENTS
                        // last-argument idiom 002442B). Clamped no-op when the
                        // operand list is exhausted (the dispatch word 011401 and
                        // the D-type second-half fetches).
                        _prefetch.Memory = _cpu.Memory;
                        // Milestone 9: a PCONT word that itself selects
                        // COND,DATOP is an argument FETCH (the ENTS/MON
                        // last-argument idiom 002442B/010522B) - the re-parse
                        // mode consumes a walk argument only then (see
                        // Prefetch500.PcontStep).
                        _prefetch.PcontStep(address,
                            w.Set != 0 && w.Cond == Conditions.CondDatop, w.Ea1Inh != 0);
                        break;
                    case PrfFadc:
                        // FADC = "fetch address code" (milestone 8): one CALL
                        // argument operand from the pending walk (the ENTS
                        // argument loop 002440B; EA -> EA2, DATOP flag).
                        _prefetch.Memory = _cpu.Memory;
                        _prefetch.FetchArgOperand(address, w.Ea1Inh != 0);
                        break;
                    case PrfWfin:
                        // WFIN = "wait for previous prefetch finished" - the
                        // synchronous model has nothing outstanding, but P
                        // has then moved on to the instruction after a jump.
                        _prefetch.WaitFinished();
                        break;
                    case PrfIsamp:
                        // ISAMP = interrupt sample (nothing delivers macro
                        // interrupts yet). It clears the index counters (5106 sheet 5), in the word
                        // after it: see CpuND500UC.Tick.
                        break;
                    default:
                        // FOPC/FARG/FOPR/ACONT - operand-pipeline steps no
                        // executed path has needed yet.
                        throw new NotImplementedException(
                            $"PRF command {Convert.ToString(w.Prf, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet");
                }
            }
        }

        /// <summary>
        /// TAG-OUT code 5, reset activate. Bit 3 is 0 for the interface of the ND-100 (NEC-01, 3.13).
        /// </summary>
        private const int TagResetActivate = 5;

        /// <summary>
        /// TAG-OUT code 4, read the control register.
        /// </summary>
        private const int TagReadControl = 4;

        /// <summary>
        /// INVALID, bit 6 of the control register: an address outside the limits of the interface (3022 sheets 4 and 6).
        /// </summary>
        private const ushort ControlInvalid = 1 << 6;

        /// <summary>
        /// Executes the pending TAG-OUT transaction (a word with <c>W,IO</c>): moves
        /// the TAG-selected 16-bit half of IODOUT out, or latches the returned 16
        /// bits into the TAG-selected half of IODIN (the other half is PRESERVED -
        /// that is what assembles the two-strobe 32-bit reads of sub 007543/007552
        /// and keeps a stale MOST half across single-word reads, which the microcode
        /// masks off with TYP,HW where it matters, e.g. the MICFU extract 007632).
        /// </summary>
        private void StrobeIo(int address)
        {
            if (_cpu.IoSink == null)
            {
                throw new NotImplementedException(
                    $"W,IO strobe at CS {Convert.ToString(address, 8)}B: no ITagOutSink attached (TAG={Convert.ToString(_regs.Tag, 8)}B)");
            }

            int tag = (int)_regs.Tag;
            bool most = (tag & 0x80) != 0;      // bit 7 = MOST half of the 32-bit IODIN/IODOUT
            ushort dataOut = most ? (ushort)(_regs.IodOut >> 16) : (ushort)_regs.IodOut;

            bool hasData = _cpu.IoSink.TagStrobe(tag, dataOut, out ushort dataIn);
            if ((tag & 0xF) == TagResetActivate)
            {
                // The interface on the ND-100 side drops the activate line (NEC-01, 3.13).
                _regs.S2 &= ~(uint)S2TrapStatus.ActivateFromNd100;
            }
            else if ((tag & 0xF) == TagReadControl && (dataIn & ControlInvalid) == 0)
            {
                // The line for terminate is TERM or INVALID (3022 sheet 6, 15G; TIN4 on 5015 sheet 3). Reading the control register clears
                // the flip-flop TERM (15H). INVALID stays, and the microprogram tests it in 007601B.
                _regs.S2 &= ~(uint)S2TrapStatus.TerminateFromNd100;
            }

            if (hasData)
            {
                if (most)
                {
                    _regs.IodIn = (_regs.IodIn & 0x0000FFFFu) | ((uint)dataIn << 16);
                }
                else
                {
                    _regs.IodIn = (_regs.IodIn & 0xFFFF0000u) | dataIn;
                }
            }
        }
    }
}
