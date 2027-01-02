//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;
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
        private readonly PrefetchControl _prefetch;

        internal Control2(CpuND500UC cpu)
        {
            _cpu = cpu;
            _regs = cpu.Regs;
            _prefetch = cpu.Prefetch;
        }

        // ----- WAIT field codes (bits 57-55; Appendix A W,* rows: raw halfword
        // values 200B/400B/600B/1000B... >> 7 give 1..7) -----
        internal const int WaitXd = 1;               // W,XD    - XD bus
        internal const int WaitIo = 2;               // W,IO    - wait for the transfer to the interface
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
        /// The transfer to the ND-100 side and the wait field. W,XD has held the clock before the word (<see cref="CpuND500UC.StartPulse"/>).
        /// </summary>
        /// <remarks>
        /// The clock of the TAG-OUT register starts the transfer: it sets IOWAIT (flip-flop 9F, 5015 sheet 3), which goes out as DATAIN and
        /// is cleared when the interface answers with DATAOUT. <c>W,IO</c> only holds the microword clock while IOWAIT is on (5015 sheet 5;
        /// guide ND-05.012.01: "wait for input / output, wait at end of cycle"). The interface answers at once here, so the wait finds the
        /// transfer done. One tag write has no wait after it: the status write of the power failure (010775B).
        /// </remarks>
        internal void Wait(ref readonly Microword w, int address)
        {
            if (_regs.TagClocked)
            {
                _regs.TagClocked = false;
                StrobeIo(address);
            }

            // ----- WAIT field. The waits for the interface (the D,TAG / W,IO / IODIN-IODOUT
            // idiom of the interface library 007540-007564 - one wait word,
            // 007564 "POPRET W,IO", serves every access), for memory and for
            // the arithmetic find the answer there already (see Clock). -----
            if (w.Wait != 0)
            {
                _regs.WaitOps++;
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
                        // EOP is an interrupt sample too (5107 sheet 3, 19A), and that clears the
                        // index counters: see CpuND500UC.Tick.
                        _prefetch.EndOfOperation(address);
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
                        _prefetch.Start(address);
                        break;
                    case PrfClear:
                        _prefetch.Clear();
                        break;
                    case PrfPcont:
                        // "Next step in prefetch".
                        _prefetch.NextStep(w.Ea1Inh != 0);
                        break;
                    case PrfFadc:
                        // "Fetch address code": an argument of a call (002440B) or a coefficient.
                        _prefetch.NextArgument(w.Ea1Inh != 0, address);
                        break;
                    case PrfWfin:
                        // "Wait for previous prefetch finished". Every step is finished in the word that asks for it here, so there is nothing to wait for.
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
        /// Executes the TAG-OUT transaction (the word that clocks the TAG-OUT register): moves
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
                    $"TAG-OUT strobe at CS {Convert.ToString(address, 8)}B: no ITagOutSink attached (TAG={Convert.ToString(_regs.Tag, 8)}B)");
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
