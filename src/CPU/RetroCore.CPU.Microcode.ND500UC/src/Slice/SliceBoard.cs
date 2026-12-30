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
    /// The address half of the slice: the address unit with its data pointers and effective address registers, and the
    /// program counters it clocks. The integer unit is in <see cref="Alu"/>, the register file in <see cref="Registers"/>.
    /// </summary>
    internal sealed class SliceBoard
    {
        private readonly CpuND500UC _cpu;
        private readonly Registers _regs;
        private readonly Prefetch500 _prefetch;

        internal SliceBoard(CpuND500UC cpu)
        {
            _cpu = cpu;
            _regs = cpu.Regs;
            _prefetch = cpu.Prefetch;
        }

        /// <summary>
        /// Address arithmetic of one microword. The result goes to EA1 and EA2 unless their clocks are stopped.
        /// </summary>
        internal uint AddressUnit(ref readonly Microword w, out bool aaActive, int address)
        {
            aaActive = w.AaCtl != 0;
            uint aaOut = 0;
            if (aaActive)
            {
                _regs.AddressArithmeticOps++;
                aaOut = AddressArithmetic(in w, address);
                if (w.Ea1Inh == 0)
                {
                    _regs.Ea1 = aaOut;
                }
                if (w.Ea2Inh == 0)
                {
                    _regs.Ea2 = aaOut;
                }
            }
            return aaOut;
        }

        /// <summary>
        /// The three program counter destinations: AD,NPC, AD,PC and AD,ILC.
        /// </summary>
        internal void ClockProgramCounters(ref readonly Microword w, bool aaActive, uint aaOut, int address)
        {
            // ----- AD,* address-destination routing (milestone 5). The AD codes
            // live in the ASEL field but ROUTE rather than read: AD,NPC (662B)
            // captures the same-word address-arithmetic output into the NPC
            // latch; AD,PC (703B) transfers the latch into P. Pinned by the
            // context-load P slot (010423 DP := ctx.P -> 010460 `AD,NPC PASSAA`
            // -> 010461 `AD,PC POPRET`) - the started program fetches from the
            // context P only through this pair. AD,ILC (666B, the instruction
            // look-ahead counter) is a counted no-op - the prefetch model
            // re-syncs from P at every PRF,START/EOP. -----
            if (w.ASelect == AselAdNpc && aaActive)
            {
                _regs.NpcLatch = aaOut;
            }
            else if (w.ASelect == AselAdPc)
            {
                // AD,PC transfers the NPC latch into P. Since milestone 8 the
                // prefetch keeps NPC in step with its consumption pointer (P
                // itself, updated at decode and each PRF,PCONT/FADC step), so
                // the AD,PC words on the CALL path (002344/002435/002446) are
                // effective no-ops here while the context-load pair (010460
                // AD,NPC PASSAA -> 010461 AD,PC) keeps its milestone-5 pin.
                //
                // ── THE MANUAL SUPPORTS THIS READING TOO (checked 2026-09-28, plan item
                // 5.1). The revert below was driven by an oracle failure, which is why the
                // plan called this "the listing overruled by the other emulator" - the most
                // load-bearing wrong-authority instance in the engine. It is not: the
                // ND-500's own Micro Program Guide backs the same conclusion structurally.
                //
                // Chapter 12 "ADDRESS ARITHMETIC" describes a SEPARATE UNIT with its own
                // operands (AA,* / AB,*), its own function control (AA+AB, PASSAA, PASSAB)
                // and its own output, "latched in the EA1 and EA2 registers". The ALU does
                // not appear in that chapter at all. The mnemonic families say the same
                // thing: AA = "ADDRESS A-OPERAND", AB = "ADDRESS B-OPERAND", AD =
                // "DESTINATION IS ...". AA/AB/AD are one unit; ALU,* and D,* are the other.
                //
                // So AD,PC takes the ADDRESS unit's output, and a word can drive BOTH units
                // at once - which is exactly what 002344B does: `D,DP` sends the ALU result
                // to DP while `AD,PC` receives the address side. Reading it as "P := the ALU
                // result" merges two units that the manual keeps apart.
                //
                // What was actually wrong was the READING of the listing, not the listing's
                // authority - and the oracle failure pointed the same way the manual does.
                //
                // ── DISPROVEN 2026-08-20, do not try this again. DETAILS.TXT
                // shows 002344B as
                //   CTRL143=1 ALU,BDIR AD,PC B,AM#31 D,DP NEXT PRF,CLEAR SLOW1
                //   AD,PC [000070 060000 ... => DEST IS PROGRAM COUNTER]
                // with NO address arithmetic enabled (group 5 = 114000 =
                // PRF,CLEAR+SLOW1 only; group 6 = 000000). That reads as "the
                // only value in the word is the ALU's AM#31, so P := AM#31",
                // and the model was implemented: P takes the ALU result on the
                // 8 words whose ALU field is non-zero (002344/002403/002414/
                // 002435/002446/002517/010503/012016), the NPC latch on the 10
                // bare ones.
                //
                // The differential oracle killed it in seconds - 18 failures,
                // the whole CALL/ENT family. The decisive one is
                // Oracle_Entd_NoFrame: `L=00005006!=00005100`. The very next
                // microword 002345B is `ALU,ADIR A,P D,L`, so L := P. The
                // functional CPU requires L = 00005006, the RETURN address;
                // loading AM#31 into P at 002344B makes L the callee 00005100
                // instead. P at 002345B is therefore the return address, and
                // 002344B does NOT deliver the ALU result to P.
                //
                // What AD,* actually is: a destination select for the ADDRESS
                // UNIT, not for the ALU result bus. The ALU value reaches DP
                // through D,DP on a separate path (that is what the prefetch
                // branches on - PRF,START fetches from DP, not P). With no AA
                // field active the address unit passes the NPC latch, which is
                // exactly the behaviour restored here.
                //
                // A RING, not a prefix - the interesting transfer is the LAST
                // one, and a boot does hundreds before it.
                if (_cpu._pTrail.Count >= 48)
                {
                    _cpu._pTrail.RemoveAt(0);
                }
                _cpu._pTrail.Add($"AD,PC at CS {Convert.ToString(address, 8)}B: P 0x{_regs.P:X8} -> 0x{_regs.NpcLatch:X8}");
                _regs.P = _regs.NpcLatch;
                if (address == CpuND500UC.CtxLoadAdPcWord)
                {
                    // SP (saved P) also follows the CONTEXT-LOAD P write (T2.1,
                    // 2026-09-19). Measured on the SINTRAN lane (CONVERT-DOM): after
                    // a domain fault the swapper is switched back in by 010460/010461
                    // (P := 0x08008255 from its context block), and while the switch
                    // microcode is still loading registers (010273...) the swapper
                    // takes a data WRITE fault. With TRAPINF bit 1 the sorter goes
                    // 011046 -> 011102 -> 011103 `A,SP D,AM#20`, so the restart
                    // address is SP. No macro instruction has been decoded since the
                    // switch, so the decode latch in Prefetch500 still held the
                    // DOMAIN's address 0x08001633 -> the swapper restarted there,
                    // mid-instruction in its own segment -> illegal instruction,
                    // "The Swapper stopped". With this latch it restarts at its own P.
                    // INFERRED: no manual or listing states when the hardware loads
                    // SP; ND-30.013.02 §8.4.1 (TST03) exercises `A,SP` but its
                    // microprogram is not on hand. Guarded by the whole package and
                    // ND500 suites plus the CONVERT-DOM microcode-lane run.
                    // ── 2026-09-28, plan item 1.2: the address match is now CHECKED rather
                    // than trusted. Keying behaviour on "the word happens to live at 010461B"
                    // breaks silently if SINTRAN patches the control store - the latch either
                    // stops firing or fires on a word nobody reasoned about, and either way SP
                    // quietly means something else. The word is snapshotted at construction and
                    // compared here, and the firings are counted, so both failure directions
                    // are visible: a changed word says so, and a run that should have loaded SP
                    // but shows zero firings says that too.
                    if (!_cpu._ctxLoadWordChecked)
                    {
                        _cpu._ctxLoadWordChecked = true;
                        _cpu._ctxLoadWordPatched = _cpu.Cs.Hi[CpuND500UC.CtxLoadAdPcWord] != _cpu._ctxLoadWordHiAtLoad
                            || _cpu.Cs.Mid[CpuND500UC.CtxLoadAdPcWord] != _cpu._ctxLoadWordMidAtLoad
                            || _cpu.Cs.Arg[CpuND500UC.CtxLoadAdPcWord] != _cpu._ctxLoadWordArgAtLoad;
                    }
                    _cpu._spLatchLoads++;
                    _regs.Sp = _regs.P;
                }
                _prefetch.AdPcSeen = true;
                if (w.SpareBit != 0 && w.DSelect == DselDp)
                {
                    // The ENTS/ENTM argument-walk redirect idiom (002435/002403:
                    // `SPAREBIT ALU,BDIR AD,PC B,AM#31 D,DP`): the prefetch is
                    // pointed back at the caller's argument list. The engine's
                    // pre-decoded walk list stands in for the re-read (INFERRED
                    // mechanism - see Prefetch500.ArmArgWalk); arming makes the
                    // following PRF,FADC / PRF,PCONT steps consume arguments
                    // (002440 loop + the 002442 last-argument PCONT).
                    _prefetch.ArmArgWalk();
                }
            }
            else if (w.ASelect == AselAdIlc && aaActive)
            {
                // AD,ILC (milestone 6): latch the AA output as the instruction
                // look-ahead address. The I-walker's probe (012272-012275) parks
                // the fault ILADDR here and then issues a MEM,RD1 under MMOD
                // bit 5, which presents THIS address to the IMM (see
                // ExecuteMemoryRequest).
                _regs.IlcLatch = aaOut;
                // ── Milestone 12: the page-op PRESENTATION idiom. The PGU/WIP
                // instruction bodies present their PHYSICAL page/group address
                // through sub 010562: DP := address (010562), MMOD bit 5 set
                // (010565), `AD,ILC PASSAA` (010566, AA = DP1 = the address).
                // An AD,ILC under MMOD bit 5 therefore latches the broadside
                // presentation on BOTH channels (the hardware home is RADDR -
                // the manual addresses the broadside group and the STS PUS/WIP
                // bits off "the real address" - kept as a separate latch so
                // the walkers' RADDR diagnostics stay intact; INFERRED item
                // 76, pinned by the page-op family tests). The address is a
                // BYTE address here; the latch is the 24-bit HALFWORD address
                // of ND-30.013.02 §3.17.8.5. ──
                if ((_regs.Mmod & 0x20) != 0)
                {
                    uint half = (aaOut >> 1) & 0xFFFFFF;
                    _regs.Imm.BroadsideHalfAddr = half;
                    _regs.Dmm.BroadsideHalfAddr = half;
                }
            }
        }

        /// <summary>
        /// Computes the address arithmetic output for a word (guide ch.12).
        /// AACTL codes (bits 51-49): AA+AB = 6, PASSAA = 4, PASSAB = 7 (Appendix A
        /// rows 175/677/678). AA sources (bits 44-43): DP1 = 0, EA1 = 1, DP2 = 2,
        /// EA2 = 3. AB sources (bits 48-45): DPARG = 10B (the sign-extended short
        /// argument; also pushes DP1 -&gt; DP2 with the argument into DP1 - guide
        /// ch.12), B = 12B, R = 14B, PC = 16B; the index-register sources (IX,
        /// 1/8IX, 2IX, 4IX, 8IX, ORAB - codes 0-6B) need the OR-selected index
        /// register and throw until a path pins them.
        /// </summary>
        private uint AddressArithmetic(ref readonly Microword w, int address)
        {
            uint aaA = w.AaSel switch
            {
                0 => _regs.Dp,       // AA,DP1
                1 => _regs.Ea1,      // AA,EA1
                2 => _regs.Dp2,      // AA,DP2
                _ => _regs.Ea2,      // AA,EA2
            };

            // PASSAA never looks at the B side - do not evaluate (and do not
            // side-effect the DP stack) for it.
            if (w.AaCtl == 4)
            {
                return aaA;
            }

            uint aaB;
            switch (w.AbSel)
            {
                case 0x8:           // AB,DPARG - sign-extended short argument
                    aaB = (uint)(int)(short)w.Sarg;
                    // DPARG pushes the DP stack with the argument (guide ch.12:
                    // "The command AB,DPARG will also cause DP1 -> DP2 with new
                    // contents in DP1").
                    _regs.Dp2 = _regs.Dp;
                    _regs.Dp = aaB;
                    break;
                case 0xA:           // AB,B
                    aaB = _regs.B;
                    break;
                case 0xC:           // AB,R
                    aaB = _regs.R;
                    break;
                case 0xE:           // AB,PC
                    aaB = _regs.P;
                    break;
                case 0x0:           // AB,IX     - index register, unscaled
                case 0x1:           // AB,1/8IX  - index register / 8 (bit strings)
                case 0x2:           // AB,2IX    - x2
                case 0x4:           // AB,4IX    - x4
                case 0x6:           // AB,8IX    - x8
                {
                    // ── Milestone 10: the scaled INDEX-REGISTER AB sources
                    // (Appendix A rows 180-186; codes decoded from the value
                    // table: IX=0, 1/8IX=1, 2IX=2, 4IX=4, 8IX=6). The index
                    // register select rides the B-operand select's low bits
                    // (def json BSUB note: "bits 117-116 are ALSO the IX0-IX3
                    // index register select") - the SMOVE body pairs each
                    // AB,IX word with the matching B,X#n read (003405B
                    // `B,X#0 ... AA+AB AB,1/8IX`). INFERRED select home,
                    // pinned by the SMOVE execution. ──
                    uint ix = _regs.X[w.BSelect & 3];
                    aaB = w.AbSel switch
                    {
                        // SIGNED: ND-05.020.01 §9.11 "When p = 1/8, the three MSBs
                        // shall be loaded with BIT 31 of the selected X-register".
                        // A logical shift turned index -8 into +0x1FFFFFFF and
                        // carried the address four segments out: CONVERT-DOM's
                        // `bi test $0x800A0C0+` at 0x080069ED read segment 5
                        // (protect violation, 1 64755B). The functional CPU had the
                        // same bug (fixed in b26a1be3e, CONVERT-DOM-A03-CARVE doc).
                        0x1 => (uint)((int)ix >> 3),
                        0x2 => ix << 1,
                        0x4 => ix << 2,
                        0x6 => ix << 3,
                        _ => ix,
                    };
                    break;
                }
                case 0x3:           // AB,ORAB - index scaled by the OR'ed data type
                {
                    if (_prefetch.Board.DescriptorSelected)
                    {
                        aaB = _prefetch.Board.ScaledDescriptorIndex();
                        break;
                    }

                    uint ix = _regs.X[w.BSelect & 3];
                    aaB = ix * (uint)Prefetch500.ElementSize(
                        _prefetch.HasInstruction ? _prefetch.OrTyp : 0);
                    break;
                }
                default:
                    // AB,IX / 1-8-scaled IX / ORAB: the index register select comes
                    // from the OR-logic - not modeled yet. EXCEPTION (milestone 6):
                    // under MMOD bit 5 the word is the I-walker's presentation
                    // probe (012275: PASSAB with a bare ABSEL) - its AB value is
                    // never consumed (the presented address is the AD,ILC latch,
                    // see ExecuteMemoryRequest), so deliver 0 instead of throwing.
                    if ((_regs.Mmod & 0x20) != 0)
                    {
                        aaB = 0;
                        break;
                    }
                    throw new NotImplementedException(
                        $"Address-arithmetic AB source {Convert.ToString(w.AbSel, 8)}B at CS {Convert.ToString(address, 8)}B: index-register AB sources are not modeled yet");
            }

            return w.AaCtl switch
            {
                6 => unchecked(aaA + aaB),      // AA+AB
                7 => aaB,                       // PASSAB
                _ => throw new NotImplementedException(
                    $"AACTL code {Convert.ToString(w.AaCtl, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet"),
            };
        }
    }
}
