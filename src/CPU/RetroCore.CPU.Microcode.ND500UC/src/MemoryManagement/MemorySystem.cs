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
    /// The way to memory: the two memory management sides (instruction and data) with the memory behind them, and the
    /// memory request a microword makes. A refused access sets the fault bit of its side in S2.
    /// </summary>
    internal sealed class MemorySystem
    {
        private readonly CpuND500UC _cpu;
        private readonly Registers _regs;
        private readonly Prefetch500 _prefetch;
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
        /// <para><b>ORMEM form</b> (MEM,RD / MEM,WR - "OR'ed type"): address, width
        /// and register-redirects come from the decoded instruction's operand via
        /// <see cref="Prefetch500.ExecuteOrMemRequest(bool, uint, int, int, out uint)"/>; the width is the OR'ed
        /// data type's element size.</para>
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

            // On the new fetch unit a result goes to a register or to memory, never to both. The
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
            // 2026-09-28, plan item 6.3). Both manuals carry a §3.17.5 "Memory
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

            // ── P5 (SWAP): a STORE that also carries its own PASSAA address.
            // Both operands are destinations, so the destination-operand rule
            // the ordinary paths use cannot pick between them - the word does,
            // through the EA latch it passes (002016B AA,EA2 = operand 2's
            // address, 002017B AA,EA1 = operand 1's). See
            // Prefetch500.ExecuteSwapWrite.
            //
            // 2026-09-21: this no longer requires ORMEM. BI SWAP has its own
            // body (000240B -> 001775B-002014B) whose two writes are PLAIN
            // `MEM,WR1` words - 002006B `PASSAA AA,EA2` and 002014B
            // `PASSAA AA,EA1` - where the W/BY/H/F body's 002016B/002017B use
            // the `MEM,WR` ORMEM composite. With the ORMEM requirement they
            // fell through to the destination-operand redirects below, which
            // resolve "the" destination and so wrote operand 1's byte into
            // operand 2's address (measured). The EA-latch rule is the same for
            // both bodies, so the gate is on the SHAPE, not on ORMEM.
            //
            // Note this deliberately keeps ExecuteSwapWrite's REFUSAL for
            // operand kinds it cannot place - D SWAP's register-pair
            // destination at 002025B still raises its honest
            // NotImplementedException rather than silently writing the wrong
            // thing, which is what a broader fix here destroyed. ──
            if (w.MemWr != 0 && aaActive && _prefetch.HasInstruction && _prefetch.SwapShape)
            {
                _prefetch.ExecuteSwapWrite(result, typ, address, aaOut);
                return;
            }

            if (w.OrMem != 0 && !board)
            {
                // OR'ed type/address: the prefetch's operand drives the request.
                // 2026-09-02: with the DOUBLE delivery shape, so a register
                // redirect writes the pair, or the least half alone for the
                // BSEL=704 collect word (the convert grid's ->D cells). An
                // unmodeled function never reaches here: the XRES guard above
                // throws on a macro destination first.
                bool pairAlso = _arithmetic.PairDelivery && w.XRes != 0 && typ == 1 && w.BSelect != BselExtResultLeast;
                bool leastOnly = w.XRes != 0 && typ == 1 && w.BSelect == BselExtResultLeast;
                if (_prefetch.ExecuteOrMemRequest(w.MemWr != 0, result, typ, address, out uint data,
                        pairAlso, _regs.Fpu.ResultLeast, leastOnly))
                {
                    _regs.MemData = data;
                }
                return;
            }

            if (Memory == null)
            {
                throw NotBuilt.At("MEMRQ at CS ", address, ": no IMicroMemory attached");
            }

            // ── Milestone 10: the conversion continuations (WCONV 002702B/
            // 002711B `ORD MEM,RD1 MEMWR=1 MEMNBY=3 ... PASSAA AA,EA2`) write
            // their result through a PLAIN request addressed off EA2 - the
            // prefetch's own latch for the DESTINATION operand. For a
            // REGISTER-mode destination the memory side must not fire (the
            // ORD already delivered; same suppression rule as the ORMEM
            // register redirect - INFERRED, guide ch.10 "if the destination
            // is a register ... same effect as a load"). Route the request
            // through the operand model: register dest = redirect, memory
            // dest = write at its EA. Gated on the OperandDest shape so no
            // previously executed AA,EA2 word (ENTF's 002432B frame write)
            // changes behavior. ──
            if (w.AaSel == 3 && aaActive && w.MemWr != 0
                && _prefetch.HasInstruction && _prefetch.OperandDest)
            {
                // 2026-09-02: the DOUBLE delivery shape rides along here too -
                // this is the site the convert grid's two ->D collect words
                // (002772B/002773B, `AA,EA2 ... MEM,RD1 MEMWR=1`) reach, and
                // without the least-half flag the BSEL=704 word's redirect
                // overwrote AM#n with the least word (measured: A2 := 0).
                if (_prefetch.ExecuteOrMemRequest(true, result, typ, address, out _,
                        _arithmetic.PairDelivery && w.XRes != 0 && typ == 1 && w.BSelect != BselExtResultLeast,
                        _regs.Fpu.ResultLeast,
                        w.XRes != 0 && typ == 1 && w.BSelect == BselExtResultLeast))
                {
                    // (write path never latches data)
                }
                return;
            }

            // ── Milestone 14: the EA1-based twin of the gate above - the
            // float/double collect words write the DESTINATION operand through
            // a plain request addressed off EA1 (F: 001110B/001275B/001276B
            // `PASSAA AA,EA1`; D: 001106B most + 001107B least at `AA+AB
            // AB,DPARG AA,EA1 4` = dest+4; the PUTBI/SETBI/CLEBI RMW writes
            // 001474B/001502B/001510B share the shape - for them the redirect
            // resolves to the same address EA1 already held, the DestFirst
            // field operand). Register destinations are ORD's business - the
            // redirect skips them (unlike the EA2 gate's integer register
            // write, which would clobber X#n on the float paths). See
            // Prefetch500.ExecuteDestOperandWrite. ──
            if (aaActive && w.MemWr != 0 && _prefetch.HasInstruction && _prefetch.OperandDest
                && w.AaSel == 1 && (w.AaCtl == 4 || (w.AaCtl == 6 && w.AbSel == 0x8)))
            {
                uint destOffset = w.AaCtl == 4 ? 0u : (uint)(int)(short)w.Sarg;
                _prefetch.ExecuteDestOperandWrite(result, typ, address, destOffset);
                return;
            }

            uint memAddress = aaActive ? aaOut : _regs.Ea1;
            int width = board && w.OrMem != 0 ? _prefetch.Board.OperandBytes(typ) : w.MemNby + 1;
            if (board && !keptPrefix && w.OrMem == 0 && !_regs.Dmm.Locked && _prefetch.Board.IsAlternativeData(memAddress))
            {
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
            // ── A macro-destination STORE whose operand is a REGISTER issues NO
            // memory cycle (2026-08-22). The store bodies pair `ORD` with
            // `MEM,RD1 MEMWR=1` as the hardware's "deliver to the macro
            // destination, whichever kind it is" idiom - the OR-logic routes the
            // value to the register file OR to memory, never both. Prefetch500's
            // WriteRegisterD now performs the register half; this suppresses the
            // memory half, which would otherwise write to an EA that was never
            // latched (EA1/EA2 only latch for MEMORY operands) and so corrupt
            // whatever the previous instruction left in EA2.
            //
            // Found via cpu-stat's `ote1=: r4` / `ote2=: r4` at 0x080047A9 and
            // 0x080047B5 - the Pascal runtime saving its Own Trap Enable around
            // writeln. The first silently corrupted memory; the second faulted
            // ("ADDRESS OUTSIDE DATA SEGMENT") only because its stale EA2 landed
            // on an unmapped page.
            if (w.MemWr != 0 && w.OrD != 0 && _prefetch.HasInstruction
                && _prefetch.StoreShape && _prefetch.OperandIsRegister)
            {
                // Deliver to the REGISTER instead. ExecuteOrMemRequest already
                // owns this routing (including the TYP,F case that targets AM#m
                // rather than X), so it is reused rather than duplicated; for a
                // register destination it writes the register and returns false
                // without touching memory. Same DOUBLE shape as the ORMEM site.
                _prefetch.ExecuteOrMemRequest(true, result, typ, address, out _,
                    _arithmetic.PairDelivery && w.XRes != 0 && typ == 1 && w.BSelect != BselExtResultLeast,
                    _regs.Fpu.ResultLeast,
                    w.XRes != 0 && typ == 1 && w.BSelect == BselExtResultLeast);
                return;
            }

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
                value = Memory.Read(la, width);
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
                        value = Memory.Read(phys, width);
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
                        value = (value << 8) | Memory.Read(phys, 1);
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
                _cpu.NotePhysWrite(la, width, value, "paging-off", la);
                Memory.Write(la, width, value);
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
                        _cpu.NotePhysWrite(phys, width, value, "translated", la);
                        Memory.Write(phys, width, value);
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
                _cpu.NotePhysWrite(phys2[i], 1, b, "page-crossing", la + (uint)i);
                Memory.Write(phys2[i], 1, b);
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
        /// A decode-time effective-address PROBE (milestone 6): the real 5018
        /// prefetches operands ahead, so an unmapped operand faults at DECODE -
        /// before the entry microword executes (the armed trap force preempts
        /// the dispatched entry). No data moves; a miss latches the fault and
        /// raises S2.
        /// </summary>
        internal void ProbeData(uint la, bool isWrite, bool operandAlt)
        {
            // Operand presentations follow the DEFAULT alternative-area
            // selection, MMOD bit 0 (milestone 6b; NEC-01 §3.17.5), OR'ed with
            // the operand's OWN ALT prefix (0310B, ND-05.009.4 §8.14 - real
            // since milestone B3; see Prefetch500.DecodedOperand.Alt).
            if (!isWrite && _cpu.Trap.PrefetchDataWaits)
            {
                return;
            }

            if (!_regs.Dmm.Locked)
            {
                _regs.NoteDataRequest(isWrite, DataAltDefault || operandAlt);
                if (!isWrite)
                {
                    // The prefetch asks only for operands that are read. The word that stores makes its own request.
                    _regs.PrefetchAskedForData = true;
                    _cpu.Trap.CheckDataAddress(la, false);
                }
            }
            if (_regs.Dmm.Translate(la, isWrite, DataAltDefault || operandAlt, out _) == MmsResult.Fault)
            {
                RaiseMmFault(_regs.Dmm);
            }
        }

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
    }
}
