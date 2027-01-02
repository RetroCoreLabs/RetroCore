//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;
using static RetroCore.CPU.Microcode.ND500UC.BusSelect;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The way to memory: the two memory management sides (instruction and data) with the memory behind them, and the
    /// memory request a microword makes. A refused access sets the fault bit of its side in S2.
    /// </summary>
    internal sealed class MemorySystem
    {
        private readonly CpuND500UC _cpu;
        private readonly Registers _regs;
        private readonly PrefetchControl _prefetch;
        private readonly ExternalArithmetic _arithmetic;

        /// <summary>The memory itself, addressed by physical byte address.</summary>
        internal IMicroMemory? Memory;

        internal MemorySystem(CpuND500UC cpu)
        {
            _cpu = cpu;
            _regs = cpu.Regs;
            _prefetch = cpu.Prefetch;
            _arithmetic = cpu.Arithmetic;
        }

        /// <summary>
        /// Executes a MEMRQ memory request (milestone 3b).
        /// </summary>
        /// <remarks>
        /// <para><b>Address translation is REAL since milestone 6</b> (the DMM
        /// channel; the milestone-3b physical simplification is gone). ALTMOD
        /// ("select APT/PTI according to first operand" / Appendix A "SELECT BIT
        /// 1 IN MEMORY MODUS") selects the ALT-mode source: MMOD bit 1 for
        /// ALTMOD words, MMOD bit 0 for plain requests (milestone 6b, INFERRED
        /// item 42; counted in <see cref="Registers.AltModRequests"/>).</para>
        /// <para>ORMEM form (MEM,RD / MEM,WR - "OR'ed type"): the width is that of
        /// the operand, and a result for a register makes no request.</para>
        /// <para><b>Plain form</b> (MEM,RD1-4 / MEM,WR1-4): the address is the
        /// address-arithmetic output when the same word activates it ("the address
        /// arithmetic activate will cause address latch to be sent to the memory
        /// system", guide ch.12), else the EA1 latch; the width is MEMNBY + 1
        /// bytes.</para>
        /// <para><b>C,MEM</b> (guide §9.4): the request only fires when the selected
        /// condition (evaluated against the previous word's result) is true.</para>
        /// <para><b>MEMMV</b> (memory move, the MEM,MVn composites): the move buffer
        /// is not modeled - throws.</para>
        /// </remarks>
        internal void Request(ref readonly Microword w, uint result, int typ,
            bool condCurrent, bool aaActive, uint aaOut, int address)
        {
            if (w.CMem != 0 && !condCurrent)
            {
                _regs.MemoryRequestsSkipped++;
                return;
            }
            if (w.MemMv != 0)
            {
                throw new NotImplementedException(
                    $"MEMMV (memory move, {w.MemNby + 1} words) at CS {Convert.ToString(address, 8)}B: the move buffer is not modeled yet");
            }

            // A result goes to a register or to memory, never to both. The
            // memory case needs nothing special: the address is in EA1 like any other.
            bool board = _prefetch.Board.Active;
            if (board && w.MemWr != 0 && w.OrD != 0 && _prefetch.Board.ResultGoesToRegister)
            {
                _regs.OrMemRegisterRedirects++;
                return;
            }

            if (board && _prefetch.Board.StopsMemoryRequest)
            {
                _regs.MemoryRequestsSkipped++;
                return;
            }

            // ── ALT-mode selection (milestone 6b). ALTMOD = "SELECT BIT 1 IN
            // MEMORY MODUS" (Appendix A row) / "select APT/PTI according to
            // first operand" (guide ch.16 symbol list): an ALTMOD request
            // consults MMOD bit 1 ("alternative address area selected by
            // AIMMOD"), a plain request the default MMOD bit 0 ("alternative
            // address area (default)") - NEC-01 §3.17.5. An ALT request
            // translates under the ALTERNATIVE domain (ADOM) and a fault
            // records PAMT = 0, steering the real walker onto its ALT arm
            // (012100 -> 012102-012104).
            //
            // THE SELECTION RULE IS DOCUMENTED BY NAME, not inferred (corrected
            // 2026-09-28). Both manuals carry a §3.17.5 "Memory
            // modus register (MMOD)" table; five of the six rows are identical
            // and only bit 1 differs in spelling - NEC-01 reads "selected by
            // AIMMOD", ND-30.013.02 reads "selected by ALTMOD". Same section
            // number, same table, so "AIMMOD" is an OCR slip for ALTMOD (L read
            // as I) and the mapping ALTMOD -> MMOD bit 1 is stated outright.
            // Bit 0 is likewise named "(default)" for the plain request. Note
            // this is ND-30.013.02's REGISTER-DESCRIPTION section, not the
            // appendix that item 6.5 found unreliable - and here it is the one
            // with the correct spelling, so "known-suspect" belongs to that
            // appendix, not to the whole document.
            //
            // What remains true is narrower and is a COVERAGE gap, not an
            // inference: no word in CONT-STORE-10611 carries ALTMOD and no
            // executed path sets MMOD bits 0-1, so nothing exercises either arm
            // and the synthetic-word tests are the only thing holding it. ──
            bool alt;
            if (w.AltMod != 0)
            {
                _regs.AltModRequests++;
                alt = (_regs.Mmod & 2) != 0;                 // MMOD bit 1 (AIMMOD)
            }
            else
            {
                alt = (_regs.Mmod & 1) != 0;                 // MMOD bit 0 (default area)
            }

            // BALT = ORMEM and an operand with the ALT prefix: gate 26B, 5109 sheet 2.
            alt |= board && w.OrMem != 0 && _prefetch.Board.OperandIsAlternative;

            // The prefetch board of the ND-500/1 drives the same line itself, for requests without ORMEM: 10A, 5018 sheet 5. (A locked
            // channel belongs to the page table walker, which reads physical addresses.)
            bool keptPrefix = board && w.OrMem == 0 && !_regs.Dmm.Locked
                && _prefetch.Board.RequestIsAlternative(w.Prf is Control2.PrfPcont or Control2.PrfEop);
            alt |= keptPrefix;

            if (w.OrMem != 0)
            {
                _prefetch.RequireOperands(address);
            }

            if (Memory == null)
            {
                throw NotBuilt.At("MEMRQ at CS ", address, ": no IMicroMemory attached");
            }

            uint memAddress = aaActive ? aaOut : _regs.Ea1;
            int width = board && w.OrMem != 0 ? _prefetch.Board.OperandBytes(typ) : w.MemNby + 1;
            if (board && !keptPrefix && w.OrMem == 0 && !_regs.Dmm.Locked && (_regs.Dmm.FaultTraps || _regs.Dmm.Domr != _regs.Dmm.Adom)
                && _prefetch.Board.IsAlternativeData(memAddress))
            {
                // Not for the request of the page table walker (012145B): it has the alternative domain in DDOMR too (012103B) and the trap off
                // (012141B), so both ways look up the same place and no protect violation can come.
                // The words for a 64-bit operand (000003B) and for a bit store (001116B) ask for the data without
                // ORMEM or ALTMOD. The manual says that the data is in the other domain (ND-05.009.4, 8.14) and uses
                // such operands: D MUL2 ALT(B.PROD), D4. The prefetch board keeps one prefix for them, and with several
                // operands it is not known which; so the engine stops here.
                throw NotBuilt.At("CS ", address, ": a request without ORMEM for an operand with the ALT prefix; how it reaches the alternative domain is not known");
            }

            // ----- MMOD bit 5 (milestone 6): "instruction memory reference from
            // micro code" (NEC-01 §3.17.5). A plain MEMRQ under this bit does NOT
            // access data memory - it PRESENTS the AD,ILC-latched address to the
            // IMM so the coming D,ITSB write lands on the right TSB slot (the
            // instruction walker's probe, 012271-012275; the bit is cleared right
            // after by the 7766 sub). -----
            if ((_regs.Mmod & 0x20) != 0)
            {
                // The request goes to instruction memory, at the address that AD,ILC latched. A LOCKED channel
                // only presents the address again: no access, no new S2 edge, and no data (items 33/37; the walker's
                // probes 012145B and 012271B to 012275B).
                if (w.MemWr == 0)
                {
                    if (ChannelRead(_regs.Imm, _regs.IlcLatch, width, out uint idata, false))
                    {
                        _regs.InstructionData = idata;
                        _regs.MemoryReads++;
                        return;
                    }
                }
                else
                {
                    if (w.DSelect != DselIdat)
                    {
                        throw NotBuilt.At("CS ", address, ": a write to instruction memory without D,IDAT; no data is on the bus");
                    }

                    // 007563B. The bus is active low, and the word gives the complement (5111 sheet 1).
                    if (ChannelWrite(_regs.Imm, _regs.IlcLatch, width, ~result, false))
                    {
                        _regs.MemoryWrites++;
                        return;
                    }
                }
                _regs.MemoryRequestsSkipped++;
                return;
            }

            // ----- Data-channel translation (milestone 6). Paging off = the
            // milestone-3b physical path, byte-identical. A TSB miss latches the
            // fault, raises S2 bit 9 and completes WITHOUT any memory access -
            // the armed trap system forces the sorter, and the REAL microcode
            // walks the tables (with paging off, 007606) and retries. -----
            if (w.MemWr != 0)
            {
                // ── MV,DINTOD (MVBUS code 3, "DATA IN TO DATA OUT" - milestone
                // 11): the write DATA is the memory DATA-IN latch (the value the
                // PREVIOUS read fetched), not the ALU result. This is the string
                // engines' copy idiom - the SMOVE W loop reads the source element
                // at 005067B (DP2 + 4*X#0) and writes it at 005070B `IX1 MEM,RD1
                // MEMWR=1 ... W,MEM AA+AB AB,4IX MV,DINTOD` (DP1 + 4*X#1); the
                // word carries NO ALU spec, so without the DIN->DOUT route the
                // engine wrote the default-ALU garbage (fn 0 = A-1) - the
                // milestone-10 "wrong source data" diverges. Same idiom at
                // 003601B/003617B/005016B-005073B (all string-block words). ──
                uint writeData = w.MvBus == 3 ? _regs.MemData : result;
                if (ChannelWrite(_regs.Dmm, memAddress, width, writeData, alt))
                {
                    _regs.MemoryWrites++;
                }
            }
            else
            {
                if (ChannelRead(_regs.Dmm, memAddress, width, out uint data, alt))
                {
                    _regs.MemoryReads++;
                    if (w.MvBus == 1)
                    {
                        // MV,DTOXBL: the read data goes to the float bus's B-least latch - the D second-half
                        // staging idiom (000067B/001323B). See Registers.XblLatch. The data-in register keeps
                        // the most significant half: after each of the 30 such words an ORB takes that half
                        // while the float unit takes the least from the latch.
                        _regs.XblLatch = data;
                    }
                    else
                    {
                        _regs.MemData = data;
                    }
                }
            }
        }

        /// <summary>
        /// A translated channel READ (milestone 6). Handles 2KB-page-crossing
        /// accesses by translating each page separately. Returns false when the
        /// access faulted (fault latched, S2 raised, memory untouched, value 0)
        /// or was a locked-channel presentation.
        /// </summary>
        internal bool ChannelRead(MmsChannel channel, uint la, int width, out uint value, bool alt = false)
        {
            value = 0;
            if (Memory == null)
            {
                throw NotBuilt.At("memory access at CS ", _cpu.State.Mpc, ": no IMicroMemory attached");
            }
            if (channel == _regs.Dmm && !channel.Locked)
            {
                _regs.NoteDataRequest(false, alt);
                _cpu.Trap.CheckDataAddress(la, false);
            }
            if (!channel.PagingOn && !channel.Locked)
            {
                channel.KeepUntranslated(la);
                if (!Memory.TryRead(la, width, out value))
                {
                    return NoAnswer(channel);
                }

                // Milestone 12: every REAL memory access marks the PUWP
                // tables (PGU on use; ChannelWrite adds WIP) - "the bit is
                // automatically set by hardware" (ND-05.009.4 §16.16/16.20).
                channel.MarkAccess(la, false);
                _cpu.LoadLogMem("R ", channel, la, la, width, value, "paging-off");
                return true;
            }
            if ((la & 0x7FF) + (uint)width <= 0x800)
            {
                switch (channel.Translate(la, false, alt, out uint phys))
                {
                    case MmsResult.Fault:
                        _cpu.LoadLogMem("R ", channel, la, 0, width, 0, "FAULT");
                        RaiseMmFault(channel);
                        return false;
                    case MmsResult.Presented:
                        _cpu.LoadLogMem("R ", channel, la, 0, width, 0, "presented(locked)");
                        return false;               // locked probe: no access, data discarded
                    default:
                        if (!Memory.TryRead(phys, width, out value))
                        {
                            return NoAnswer(channel);
                        }

                        channel.MarkAccess(phys, false);    // milestone 12: PGU
                        _cpu.LoadLogMem("R ", channel, la, phys, width, value, "");
                        return true;
                }
            }
            // Page-crossing: translate byte by byte (each page separately).
            for (int i = 0; i < width; i++)
            {
                switch (channel.Translate(la + (uint)i, false, alt, out uint phys))
                {
                    case MmsResult.Fault:
                        RaiseMmFault(channel);
                        value = 0;
                        return false;
                    case MmsResult.Presented:
                        value = 0;
                        return false;
                    default:
                        if (!Memory.TryRead(phys, 1, out uint oneByte))
                        {
                            value = 0;
                            return NoAnswer(channel);
                        }

                        value = (value << 8) | oneByte;
                        channel.MarkAccess(phys, false);    // milestone 12: PGU per page
                        break;
                }
            }
            return true;
        }

        internal bool ChannelWrite(MmsChannel channel, uint la, int width, uint value, bool alt = false)
        {
            if (Memory == null)
            {
                throw NotBuilt.At("memory access at CS ", _cpu.State.Mpc, ": no IMicroMemory attached");
            }
            _cpu.NoteLogicalWrite(la, width, value);
            if (channel == _regs.Dmm && !channel.Locked)
            {
                _regs.NoteDataRequest(true, alt);
                _cpu.Trap.CheckDataAddress(la, true);
            }
            if (!channel.PagingOn && !channel.Locked)
            {
                channel.KeepUntranslated(la);
                // Paging off: the logical address IS the physical one.
                if (!Memory.TryWrite(la, width, value))
                {
                    return NoAnswer(channel);
                }

                _cpu.NotePhysWrite(la, width, value, "paging-off", la);
                channel.MarkAccess(la, true);       // milestone 12: PGU + WIP
                _cpu.LoadLogMem("Wr", channel, la, la, width, value, "paging-off");
                return true;
            }
            if ((la & 0x7FF) + (uint)width <= 0x800)
            {
                switch (channel.Translate(la, true, alt, out uint phys))
                {
                    case MmsResult.Fault:
                        _cpu.LoadLogMem("Wr", channel, la, 0, width, value, "FAULT");
                        RaiseMmFault(channel);
                        return false;
                    case MmsResult.Presented:
                        _cpu.LoadLogMem("Wr", channel, la, 0, width, value, "presented(locked)");
                        return false;
                    default:
                        if (!Memory.TryWrite(phys, width, value))
                        {
                            return NoAnswer(channel);
                        }

                        _cpu.NotePhysWrite(phys, width, value, "translated", la);
                        channel.MarkAccess(phys, true);     // milestone 12: PGU + WIP
                        _cpu.LoadLogMem("Wr", channel, la, phys, width, value, "");
                        return true;
                }
            }
            // Page-crossing write: all pages must translate BEFORE any byte is
            // stored (a half-done store would corrupt the retry).
            Span<uint> phys2 = stackalloc uint[4];
            for (int i = 0; i < width; i++)
            {
                switch (channel.Translate(la + (uint)i, true, alt, out phys2[i]))
                {
                    case MmsResult.Fault:
                        RaiseMmFault(channel);
                        return false;
                    case MmsResult.Presented:
                        return false;
                }
            }
            for (int i = 0; i < width; i++)
            {
                uint b = (uint)(value >> ((width - 1 - i) * 8)) & 0xFF;
                if (!Memory.TryWrite(phys2[i], 1, b))
                {
                    return NoAnswer(channel);
                }

                _cpu.NotePhysWrite(phys2[i], 1, b, "page-crossing", la + (uint)i);
                channel.MarkAccess(phys2[i], true);         // milestone 12: PGU + WIP per page
            }
            return true;
        }

        /// <summary>
        /// An instruction-stream read for the prefetch (milestone 6): translated
        /// through the IMM. Returns false when the fetch faulted (decode must
        /// abort structurally; the trap force dispatches the walker).
        /// </summary>
        internal bool InstrRead(uint la, int width, out uint value)
        {
            _prefetchReads = true;
            bool ok = ChannelRead(_regs.Imm, la, width, out value);
            _prefetchReads = false;
            return ok;
        }

        // The read is one of the prefetch, and not of a microword (the look-up of an instruction page has MEM,RD1 at ILC, 012275B).
        private bool _prefetchReads;

        /// <summary>
        /// An ADDRESS-ONLY operand presentation (2026-08-18): the LADDR family
        /// (carved entries 000442B-000450B) reads the operand's effective
        /// address back through <c>A,XD,DLADDR</c> and never touches the
        /// operand, so the address is only LATCHED - not translated, and it can
        /// never page-fault. See <see cref="MmsChannel.Present"/> for the full
        /// citation trail and the real-SINTRAN measurement that pinned it.
        /// </summary>
        internal void PresentDataAddress(uint la)
        {
            _regs.Dmm.Present(la);
        }

        /// <summary>The default alternative-address-area selection for operand
        /// presentations and OR'ed-type requests: MMOD bit 0 ("Alternative
        /// address area (default)", NEC-01 §3.17.5). Zero on every executed
        /// real path - INFERRED item 42.</summary>
        internal bool DataAltDefault => (_regs.Mmod & 1) != 0;

        /// <summary>
        /// Raises the S2 memory-failure bit for a channel fault: bit 8
        /// (instruction failure) / bit 9 (data failure) - NEC-01 §3.17.3. A fault of the
        /// prefetch waits in <see cref="Registers.ProgramPageMissing"/>. The
        /// armed trap system (TRAPONOFF and the trap gate) then forces the
        /// micro-trap sorter at the next tick.
        /// </summary>
        private void RaiseMmFault(MmsChannel channel)
        {
            if (_prefetchReads)
            {
                _regs.ProgramPageMissing = true;
            }
            else
            {
                _regs.S2 |= channel.IsInstructionSide ? 1u << 8 : 1u << 9;
            }

            _cpu.NoteMmFault(channel);
        }

        /// <summary>
        /// The memory did not answer a request: the cache control board of the channel ends the wait itself.
        /// </summary>
        /// <remarks>
        /// Cache control 5017, print of 10 March 1981. Sheet 4: while a request waits, counter 1D counts the clock TOC; its top bit gives TIM, which
        /// sets the timeout flip-flop 2H (TIMO) and, as TMC, clears the request the way an answer does, so the processor gets its data ready (PDAR,
        /// sheet 3). Sheet 6: gate 3A gives the trap TRP from TIMO with TIMOE, bit 7 of control register 1, and TRP leaves the board on the one trap
        /// line of the board (sheet 3, buffer 14B), the line a translation fault uses. NEC-01 3.17.3 has memory out of range among the causes of the
        /// two failure bits of S2. With the trap off the wait ends the same way, but what the processor then reads is not on the drawings: that is
        /// an error here, and not a made up value.
        /// </remarks>
        /// <param name="channel">
        /// The channel of the request.
        /// </param>
        /// <returns>
        /// False, always: the request gave nothing.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool NoAnswer(MmsChannel channel)
        {
            if (!channel.MemoryTimeout())
            {
                throw NotBuilt.At("memory did not answer at CS ", _cpu.State.Mpc,
                    " and the timeout trap is off (bit 7 of control register 1): what the processor reads then is not known");
            }

            RaiseMmFault(channel);
            return false;
        }
    }
}
