//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   The RISC-V Instruction Set Manual, Volume I: Unprivileged ISA (20240411):
//     "RV32I Base Integer Instruction Set" (integer computational instructions, control
//     transfer), "RV64I Base Integer Instruction Set" (the *W forms, 6-bit shift amounts),
//     "M Extension for Integer Multiplication and Division" (MULH*, and the table of
//     division by zero and overflow results).
//   Intel 64 and IA-32 Architectures Software Developer's Manual, Volume 2 (IMUL, MUL, IDIV, DIV,
//     SHL/SHR/SAR count masking: 6 bits for 64-bit operands, 5 bits for 32-bit ones).
//

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.NativeCode;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.CPU.RiscV
{
    public partial class CpuRiscV
    {
        // Byte offsets in CpuStateRiscV of x0 (x1 to x31 follow it, 8 bytes apart) and PC.
        private static readonly int s_jitX0 = JitFieldOffset(0);
        private static readonly int s_jitPc = JitFieldOffset(1);
        private static readonly int s_jitRamBase = JitFieldOffset(2);
        private static readonly int s_jitPage = JitFieldOffset(3);
        private static readonly int s_jitChains = JitFieldOffset(4);
        private static readonly int s_jitStop = JitFieldOffset(5);
        private static readonly int s_jitRamStart = JitFieldOffset(6);
        private static readonly int s_jitReservationAddress = JitFieldOffset(7);
        private static readonly int s_jitReservationSize = JitFieldOffset(8);
        private static readonly int s_jitStatus = JitFieldOffset(9);
        private static readonly int s_jitRecheck = JitFieldOffset(10);
        private static readonly int s_jitExitSite = JitFieldOffset(11);
        private static readonly int s_jitNotRun = JitFieldOffset(12);

        // The most guest instructions one block translates.
        private const int JitMaxInstructions = 512;

        // What one guest instruction of a region is to the translator.
        private const byte JitPlain = 0;      // integer computation
        private const byte JitBranch = 1;     // conditional branch
        private const byte JitJump = 2;       // JAL
        private const byte JitIndirect = 3;   // JALR: always the block's last instruction
        private const byte JitMemory = 4;     // integer load or store: leaves before itself on a miss
        private const byte JitStatus = 5;     // CSR instruction on sstatus: may leave after itself

        // Translates the code at pc (offset in ram) into one block: the straight line of RV64I and
        // M integer instructions, integer loads and stores, branches, JAL and JALR from pc to the
        // first instruction it does
        // not translate, the end of the page or of RAM, or JitMaxInstructions. Branches and jumps
        // to an instruction of the block go there; any other target leaves the block. guestBytes
        // is how many guest bytes from pc the code depends on (the translated instructions and the
        // one that stopped the walk, so a change to it makes the block again). An RV32 hart gets
        // the same translation with 32-bit results (see JitRv32). instructions is how many guest
        // instructions the block translates, 0 for the block that runs nothing.
        // firstSegment is how many of them its first segment charges to the step budget at the
        // start: called with less budget than that, the block runs nothing.
        //
        // context and space are the block's key words (JitBlock): a branch, JAL or the end of the
        // walk that leaves for a PC in the same page goes on into the block for that PC made under
        // the same words, when there is one (JitLeave). chainEntry is where the code another block
        // jumps in at starts, -1 for a block that translates nothing.
        private byte[] TranslateJitBlock(ulong pc, ulong context, ulong space, byte[] ram, int offset, out int guestBytes, out int instructions, out int firstSegment, out int chainEntry)
        {
            int pageLeft = 0x1000 - (int)(pc & 0xFFFul);
            int ramLeft = ram.Length - offset;
            int limit = pageLeft < ramLeft ? pageLeft : ramLeft;
            guestBytes = 0;
            instructions = 0;
            firstSegment = 0;
            chainEntry = -1;
            bool rv32 = _xlen == Xlen.Rv32;

            // The walk: each instruction's offset from pc, its 32-bit form and length, its kind.
            int[] at = new int[JitMaxInstructions + 1];
            uint[] words = new uint[JitMaxInstructions];
            byte[] lengths = new byte[JitMaxInstructions];
            byte[] kinds = new byte[JitMaxInstructions];
            int n = 0;
            int bytes = 0;
            while (n < JitMaxInstructions && bytes + 2 <= limit)
            {
                uint ir = BinaryPrimitives.ReadUInt16LittleEndian(ram.AsSpan(offset + bytes));
                uint word;
                int length;
                if (_hasC && (ir & 0x3u) != 0x3u)
                {
                    word = _expand16[ir];
                    length = 2;
                }
                else
                {
                    if (bytes + 4 > limit) break;
                    word = BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan(offset + bytes));
                    length = 4;
                }
                guestBytes = bytes + length;
                ref DecodeEntry e = ref RiscVInstructionset.Lookup(_decode, word);
                if ((word & e.Mask) != e.Match) break;          // illegal here: ExecuteOne traps
                int kind = JitKind(word, pc + (ulong)bytes, e.Mask, e.Match, (byte)(context & 3ul));
                if (kind < 0) break;
                at[n] = bytes;
                words[n] = word;
                lengths[n] = (byte)length;
                kinds[n] = (byte)kind;
                n++;
                bytes += length;
                if (kind == JitIndirect) break;
            }
            at[n] = bytes;
            _jitMade = null;
            if (n == 0) return X64Code.LeaveAtOnce();
            if (guestBytes < bytes) guestBytes = bytes;
            instructions = n;

            // Where each instruction's guest offset lands in the walk, for jumps inside the block.
            int[] index = new int[(bytes >> 1) + 1];
            for (int i = 0; i < n; i++) index[at[i] >> 1] = i + 1;

            // Heads: the start, every in-block jump target, every instruction after a branch or jump.
            bool[] head = new bool[n + 1];
            head[0] = true;
            // The heads a branch or jump further on in the block goes back to.
            bool[] loop = new bool[n + 1];
            for (int i = 0; i < n; i++)
            {
                if (JitInSegment(kinds[i])) continue;
                head[i + 1] = true;
                if (kinds[i] == JitIndirect) continue;
                int target = JitTargetIndex(pc, at, index, n, bytes, i, words[i]);
                if (target < 0) continue;
                head[target] = true;
                if (target <= i) loop[target] = true;
            }

            X64Block block = new X64Block(s_jitPc, _jitBlocks, context, space, _jitAssembler!);
            X64Assembler a = block.Asm;
            X64Label[] labels = new X64Label[n];
            for (int i = 0; i < n; i++) labels[i] = a.CreateLabel();
            JitMemoryTables tables = _jitMemory!;
            block.UseFetchTable(tables.FetchesFor(context), s_jitRamBase, s_jitPage);
            // An exit to a fixed PC is a patch site: once the block there has code, ChainJitBlocks
            // writes a direct jump to its chain entry over the site (PatchJitExit).
            block.UseExitSites(s_jitExitSite);
            block.UseLeaveByte(s_jitStop);
            if (_jitNotes != null) block.UseNotRunCount(s_jitNotRun);
            _jitMade = block;
            block.Begin();
            int segmentLast = 0;
            for (int i = 0; i < n; i++)
            {
                ulong ipc = pc + (ulong)at[i];
                if (head[i])
                {
                    int end = i;
                    while (JitInSegment(kinds[end]) && end + 1 < n && !head[end + 1]) end++;
                    block.Head(ref labels[i], ipc, end - i + 1, loop[i]);
                    if (_jitNotes != null)
                    {
                        // Only a jump to itself can come here again with nothing run in between, and it always runs to its end.
                        bool toItself = i == end && (kinds[i] == JitIndirect
                            || (!JitInSegment(kinds[i]) && JitTargetIndex(pc, at, index, n, bytes, i, words[i]) == i));
                        NoteSegment(_jitNotes, a, (uint)ipc, lengths.AsSpan(i, end - i + 1), toItself);
                    }
                    segmentLast = end;
                    if (i == 0) firstSegment = end + 1;
                }
                uint word = words[i];
                switch (kinds[i])
                {
                    case JitPlain:
                        EmitJitPlain(a, word, ipc, rv32);
                        break;
                    case JitMemory:
                        // A miss leaves before this instruction: it and the rest of its segment,
                        // which the head counted, did not run.
                        EmitJitMemory(block, tables, context, word, block.ExitTo(ipc, segmentLast - i + 1), rv32);
                        break;
                    case JitStatus:
                        // A leave after it skips the rest of its segment, which the head counted.
                        EmitJitStatus(block, word, ipc, lengths[i], segmentLast - i, rv32);
                        break;
                    case JitBranch:
                        EmitJitBranch(block, labels, word, ipc, JitTargetIndex(pc, at, index, n, bytes, i, word), rv32);
                        break;
                    case JitJump:
                        EmitJitJump(block, labels, word, ipc, lengths[i], JitTargetIndex(pc, at, index, n, bytes, i, word), rv32);
                        break;
                    default:
                        EmitJitIndirect(block, word, ipc, lengths[i], rv32);
                        break;
                }
            }
            // Ran off the end of the walk: leave with PC at the next instruction.
            if (kinds[n - 1] != JitJump && kinds[n - 1] != JitIndirect)
            {
                a.jmp(JitLeave(block, pc, JitPcOf(pc + (ulong)bytes, rv32)));
            }
            // Where a block of this page jumps in: the checks RunAhead and FindJitBlock make
            // before a call that still matter inside generated code (the guest bytes, the stop),
            // then the first head.
            block.ChainEntry(labels[0], pc, ram.AsSpan(offset, guestBytes), s_jitPage, s_jitStop, s_jitChains);
            long laid = System.Diagnostics.Stopwatch.GetTimestamp();
            JitHostInstructionsMade += a.InstructionCount;
            byte[] code = block.Finish(out chainEntry);
            JitLayoutTicks += System.Diagnostics.Stopwatch.GetTimestamp() - laid;
            return code;
        }

        // Writes the code that notes a segment for the debugger's list of the last instructions, in as many records as it
        // needs. The lengths go along, so the list does not depend on what the memory holds later.
        private static void NoteSegment(X64InstructionNotes notes, X64Assembler a, uint pc, ReadOnlySpan<byte> lengths, bool toItself)
        {
            uint shortOnes = 0;
            int count = 0;
            uint first = pc;
            for (int i = 0; i < lengths.Length; i++)
            {
                if (lengths[i] == 2) shortOnes |= 1u << count;
                count++;
                pc += lengths[i];
                if (count < RecentInstructions.MostInRecord && i + 1 < lengths.Length) continue;
                notes.Write(a, RecentInstructions.Record(first, count, shortOnes), toItself);
                first = pc;
                count = 0;
                shortOnes = 0;
            }
        }

        // The label that leaves a block at pc (in the block's page) for target at a segment's
        // end: on into the block for target in the same call, through X64Block.ChainTo when target
        // is in the same 4 KiB page, else through X64Block.ChainToPage when target's page is in
        // the fetch table of the block's mode (JitMemoryTables.NoteFetch); otherwise back to the
        // hart.
        //
        // Going on in the same page skips nothing the hart's own loop between blocks
        // (ChainJitBlocks) checks. CodeAddress answers for a page, so it answers the same at
        // target as at the block's start, which RunAhead checked: the same fetch page, PMP and
        // RAM window, since generated code changes no CSR, no privilege and no mapping. Interrupts
        // and the hart's own stop cannot change inside generated code (an instruction that could
        // ends the block before it). What can change is the code at target, by a store or a
        // device, so the chain entry compares the target block's guest bytes in the page as
        // FindJitBlock would; and whether somebody watches, which another thread may change, so the chain
        // entry checks JitStop. The lookup checks PC, mode and the address-space word (0: SATP is
        // not in the key), as FindJitBlock does.
        //
        // Going on into another page skips the same checks, and the one that differs between
        // pages: CodeAddress for target's page. A fetch table entry is written only where the hart
        // was about to enter generated code in that page, so CodeAddress answered yes for it, and
        // it is emptied with the load and store tables whenever that answer may change (satp, a
        // translation forgotten or flushed, PMP, the RAM window; each mode has its own). Measured
        // 2026-11-01 on the first 8 billion desktop-boot instructions: 18.1 million calls ended at
        // a branch or JAL to another page.
        //
        // Measured 2026-11-01 on the first 2 billion instructions of the Debian desktop boot with
        // the JIT on: 68.6 million of the 72.2 million calls to generated code came from the
        // hart's loop going on from one block to the next, 42.3 million of them in the same page.
        private static X64Label JitLeave(X64Block block, ulong pc, ulong target)
            => ((pc ^ target) >> 12) == 0 ? block.ChainTo(target) : block.ChainToPage(target);

        // The kind of an instruction the translator writes code for, or -1 for one it does not
        // (it ends the walk and runs in ExecuteOne). Only exact base and M encodings, the
        // integer loads and stores (their C forms arrive here expanded), FENCE, and the Zbb
        // instructions of CpuRiscV.JitBitmanip.cs when the hart decoded them with their own entry
        // (mask and match are the decode entry's): the bit manipulation instructions share OP,
        // OP-IMM and their 32-bit forms with other funct7 values. Without C, a jump or branch to an
        // address that is not 4-byte aligned traps (instruction-address-misaligned), so it is not
        // translated.
        //
        // FENCE (funct3 0, any fm, pred, succ, rs1 and rd, so FENCE.TSO and PAUSE too) does nothing
        // in this hart (Instructions/System.cs: every access completes before the next one starts),
        // so it is translated as an instruction that does nothing and is counted. FENCE.I (funct3
        // 1) is not, and ends the block. Measured 2026-11-01 on the first 2 billion desktop-boot
        // instructions with the JIT on: 2.07 million decoded runs started at a FENCE, and 1.5
        // million at orc.b, clz, ctz or rev8.
        //
        // On RV32 (JitRv32) the encodings RV32 does not have are refused here too, though the
        // decoder has already ended the walk at them: the W forms (OP-IMM-32, OP-32), LD, LWU, SD,
        // the D atomics, and a shift immediate with bit 25 set. The Zbb instructions are matched
        // against RV32's own encodings there (CpuRiscV.JitBitmanip.cs, s_jitZbb32Mask).
        //
        // The six CSR instructions on sstatus (0x100) are translated in S- and M-mode (priv, the
        // block's mode word's low bits) on a hart with S-mode, where the access is always legal
        // (CSRFile.TryAccess: the CSR's privilege is S, and sstatus has no other condition);
        // anywhere else they trap or do not exist, which the hart does itself. See EmitJitStatus.
        // Measured 2026-11-02 on desktop-boot billions 9 to 28 with the JIT on: 68 million block
        // lookups found a block that translated nothing, most of them starting at an sstatus
        // CSR instruction (CSRRS 15 million, CSRRCI 14 million, CSRRC 3.4 million, CSRRSI 1.5
        // million, CSRRW 1.3 million).
        private int JitKind(uint word, ulong pc, uint mask, uint match, byte priv)
        {
            uint opcode = word & 0x7Fu;
            uint f3 = (word >> 12) & 7u;
            uint f7 = word >> 25;
            bool rv32 = _xlen == Xlen.Rv32;
            int zbb = JitZbb(word, rv32);
            if (zbb >= 0) return JitZbbTranslated(zbb, mask, match, rv32) ? JitPlain : -1;
            switch (opcode)
            {
                case 0x0Fu:                                             // MISC-MEM: FENCE only
                    return f3 == 0u && mask == 0x0000707Fu && match == 0x0000000Fu ? JitPlain : -1;
                case 0x37u:                                             // LUI
                case 0x17u:                                             // AUIPC
                    return JitPlain;
                case 0x13u:                                             // OP-IMM
                    if (rv32)
                    {
                        // RV32 shift amounts are 5 bits: shamt[5] set is reserved.
                        if (f3 == 1u) return f7 == 0u ? JitPlain : -1;
                        if (f3 == 5u) return f7 == 0u || f7 == 0x20u ? JitPlain : -1;
                        return JitPlain;
                    }
                    if (f3 == 1u) return (word >> 26) == 0u ? JitPlain : -1;
                    if (f3 == 5u) return (word >> 26) == 0u || (word >> 26) == 0x10u ? JitPlain : -1;
                    return JitPlain;
                case 0x1Bu:                                             // OP-IMM-32
                    if (rv32) return -1;
                    if (f3 == 0u) return JitPlain;
                    if (f3 == 1u) return f7 == 0u ? JitPlain : -1;
                    if (f3 == 5u) return f7 == 0u || f7 == 0x20u ? JitPlain : -1;
                    return -1;
                case 0x33u:                                             // OP
                    if (f7 == 0u || f7 == 1u) return JitPlain;
                    return f7 == 0x20u && (f3 == 0u || f3 == 5u) ? JitPlain : -1;
                case 0x3Bu:                                             // OP-32
                    if (rv32) return -1;
                    if (f7 == 1u) return f3 == 0u || f3 >= 4u ? JitPlain : -1;
                    if (f7 == 0u) return f3 == 0u || f3 == 1u || f3 == 5u ? JitPlain : -1;
                    return f7 == 0x20u && (f3 == 0u || f3 == 5u) ? JitPlain : -1;
                case 0x63u:                                             // BRANCH
                    if (f3 == 2u || f3 == 3u) return -1;
                    if (!_hasC && ((pc + (ulong)(long)BImmediate(word)) & 3ul) != 0) return -1;
                    return JitBranch;
                case 0x6Fu:                                             // JAL
                    if (!_hasC && ((pc + (ulong)(long)JImmediate(word)) & 3ul) != 0) return -1;
                    return JitJump;
                case 0x03u:                                             // LOAD: LB LH LW LD LBU LHU LWU
                    if (rv32 && (f3 == 3u || f3 == 6u)) return -1;      // LD and LWU are RV64 only
                    return f3 == 7u ? -1 : JitMemory;
                case 0x23u:                                             // STORE: SB SH SW SD
                    return f3 <= (rv32 ? 2u : 3u) ? JitMemory : -1;     // SD is RV64 only
                case 0x2Fu:                                             // AMO: LR, SC and the AMOs, W and D
                    // Only what the decoder has as LR (rs2 fixed at 0) or as SC or an AMO: any other
                    // funct5 (a reserved one, or one this hart does not have) is the illegal
                    // entry, whose mask is 0, and traps in the hart.
                    if (f3 != 2u && (f3 != 3u || rv32)) return -1;      // the D forms are RV64 only
                    if (mask == 0xF9F0707Fu) return (word >> 27) == 0x02u ? JitMemory : -1;
                    return mask == 0xF800707Fu && JitAmoKnown(word >> 27) ? JitMemory : -1;
                case 0x73u:                                             // SYSTEM: CSR instructions on sstatus only
                    if (f3 == 0u || f3 == 4u || mask != 0x0000707Fu || (word >> 20) != CSRFile.SSTATUS) return -1;
                    return priv >= CpuStateRiscV.PRIV_S && _regs.State.Csrs.HasS ? JitStatus : -1;
                case 0x67u:                                             // JALR
                    // Without C a target with bit 1 set traps; the target is known only at run time.
                    return f3 == 0u && _hasC ? JitIndirect : -1;
                default:
                    return -1;
            }
        }

        // The funct5 values EmitJitAtomic translates with the SC/AMO mask: SC and the nine AMOs of
        // the A extension (Vol I, "Atomic Memory Operations"). AMOCAS (Zacas) and the rest are not.
        private static bool JitAmoKnown(uint f5)
            => f5 == 0x00u || f5 == 0x01u || f5 == 0x03u || f5 == 0x04u || f5 == 0x08u || f5 == 0x0Cu
               || f5 == 0x10u || f5 == 0x14u || f5 == 0x18u || f5 == 0x1Cu;

        // The walk index of a branch or JAL's target when it is an instruction of the block, else -1.
        private static int JitTargetIndex(ulong pc, int[] at, int[] index, int n, int bytes, int i, uint word)
        {
            long imm = (word & 0x7Fu) == 0x63u ? BImmediate(word) : JImmediate(word);
            long target = at[i] + imm;
            if (target < 0 || target >= bytes || (target & 1) != 0) return -1;
            int t = index[target >> 1] - 1;
            return t >= 0 && t < n ? t : -1;
        }

        // JitRv32: how an RV32 hart is translated. The hart keeps an RV32 register sign-extended
        // to 64 bits (Rv32.Fix in Xlen.cs, "legal form"), and the PC and every address
        // zero-extended (Rv32.Zext: Instructions/Branch.cs, LoadStore.cs, Atomic.cs). So:
        //  - AND, OR, XOR and their immediates, SLT, SLTU, SLTI, SLTIU, the branches and LUI give
        //    the same result on the 64-bit forms: the operation on two sign-extended words is the
        //    sign-extended result, and unsigned order between sign-extended words is their order
        //    as 32-bit unsigned numbers. The hart's own handlers use the 64-bit forms the same way.
        //  - ADD, SUB, ADDI, the shifts and MUL are made on the low words and sign-extended, as
        //    ADDW and the other W forms are on RV64 (x86's 32-bit shifts mask the count to 5 bits,
        //    as RV32 does); DIV, DIVU, REM and REMU are DIVW, DIVUW, REMW and REMUW
        //    (EmitJitMulDiv32), which give RV32's results on the low words sign-extended.
        //  - MULH, MULHSU and MULHU take the full 64-bit product of the words, which fits.
        //  - AUIPC and the link of JAL and JALR are sign-extended; branch, JAL and JALR targets,
        //    the next instruction's PC and every load, store and atomic address are cut to 32
        //    bits (JitPcOf, and mov eax, eax on the address).

        // Kinds that stay inside a segment: they never end one, and the head counts them with it.
        private static bool JitInSegment(byte kind) => kind == JitPlain || kind == JitMemory || kind == JitStatus;

        // CSRRW, CSRRS, CSRRC and their immediate forms on sstatus (0x100), in S- or M-mode on a
        // hart with S-mode (JitKind), as Instructions/System.cs CsrAccess and CSRFile do them:
        //  - rd gets the old value: mstatus's sstatus bits (SstatusView), SD (bit 63 on RV64, 31 on
        //    RV32) when FS is Dirty (CSRFile.StatusDirty), and on RV64 UXL = 2 (bits 33:32); on
        //    RV32 sign-extended, as every RV32 register is kept (X.Fix).
        //  - CSRRW and CSRRWI always write; CSRRS and CSRRC only when rs1 is not x0, their
        //    immediate forms only when the immediate is not 0. The write changes only the writable
        //    sstatus bits (SstatusWritable, without FS on a hart without F): swap takes them from
        //    the operand, set ORs the operand's in, clear takes them out (ReadModifyWriteBase is
        //    the value read for sstatus). Only the operand's low 32 bits can reach mstatus.
        //  - The operand is read before rd is written, so rd = rs1 works as in the hart.
        // A write that turned SIE on, which may have made a pending supervisor interrupt takeable,
        // or that changed SUM, MXR or FS, which are part of the block's mode word (JitContextBits),
        // leaves the block after the instruction with JitRecheck set, so that RunAhead takes
        // the interrupt or finds the block for the new mode, as after the decoded run that the
        // instruction ends in the hart. Turning SIE off, or changing SPIE or SPP, makes no
        // interrupt takeable and changes nothing a block depends on, so the block goes on.
        // rax, rcx, rdx and r8 are used; mstatus is reached through JitStatus.
        private void EmitJitStatus(X64Block block, uint word, ulong pc, int length, int notRun, bool rv32)
        {
            X64Assembler a = block.Asm;
            CSRFile csrs = _regs.State.Csrs;
            uint f3 = (word >> 12) & 7u;
            uint rd = (word >> 7) & 31u;
            uint rs1 = (word >> 15) & 31u;
            uint op = f3 & 3u;                                          // 1 swap, 2 set, 3 clear
            bool immediate = f3 >= 5u;
            bool writes = op == 1u || rs1 != 0;
            uint writable = csrs.HasF ? CSRFile.SstatusWritable : CSRFile.SstatusWritable & ~CSRFile.MSTATUS_FS;
            uint mode = JitContextBits & writable;

            a.mov(r8, __qword_ptr[X64Block.State + s_jitStatus]);
            a.mov(edx, __dword_ptr[r8]);                                // mstatus before
            if (writes)
            {
                if (immediate) a.mov(ecx, (int)rs1);
                else if (rs1 == 0) a.xor(ecx, ecx);
                else a.mov(ecx, __dword_ptr[X64Block.State + JitX(rs1)]);
                a.and(ecx, (int)writable);
                a.mov(eax, edx);
                if (op == 1u)
                {
                    a.and(eax, unchecked((int)~writable));
                    a.or(eax, ecx);
                }
                else if (op == 2u)
                {
                    a.or(eax, ecx);
                }
                else
                {
                    a.not(ecx);
                    a.and(eax, ecx);
                }
                a.mov(__dword_ptr[r8], eax);                            // mstatus after
            }
            if (rd != 0)
            {
                // The old value, from edx (mstatus before).
                a.mov(eax, edx);
                a.and(eax, (int)CSRFile.SstatusView);
                a.mov(ecx, edx);                                        // SD: FS (bits 14:13) is 11
                a.shr(ecx, 1);
                a.and(ecx, edx);
                a.shr(ecx, 13);
                a.and(ecx, 1);
                if (rv32)
                {
                    a.shl(ecx, 31);
                    a.or(eax, ecx);
                    a.movsxd(rax, eax);
                }
                else
                {
                    a.shl(rcx, 63);
                    a.or(rax, rcx);
                    a.mov(rcx, 2L << 32);                               // UXL = 2
                    a.or(rax, rcx);
                }
                a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
            }
            if (writes)
            {
                // Leave when (after ^ before) & mode, or after & ~before & SIE, is not 0.
                X64Label on = a.CreateLabel();
                a.mov(eax, __dword_ptr[r8]);
                a.mov(ecx, eax);
                a.xor(ecx, edx);
                a.and(eax, ecx);
                a.and(eax, (int)CSRFile.MSTATUS_SIE);
                a.and(ecx, (int)mode);
                a.or(ecx, eax);
                a.je(on);
                a.mov(__byte_ptr[X64Block.State + s_jitRecheck], 1);
                a.jmp(block.ExitTo(JitPcOf(pc + (ulong)length, rv32), notRun));
                a.Label(ref on);
            }
        }

        // pc as the hart keeps it: cut to 32 bits on RV32.
        private static ulong JitPcOf(ulong pc, bool rv32) => rv32 ? (uint)pc : pc;

        // An integer computation: reads its sources from the state, writes rd back. An instruction
        // with rd = x0 writes nothing (none of these has another effect) but is still counted.
        // FENCE writes nothing whatever its rd field holds. rv32: see JitRv32.
        private static void EmitJitPlain(X64Assembler a, uint word, ulong pc, bool rv32)
        {
            if ((word & 0x7Fu) == 0x0Fu) return;                        // FENCE
            uint rd = (word >> 7) & 31u;
            if (rd == 0) return;
            int zbb = JitZbb(word, rv32);
            if (zbb >= 0)
            {
                EmitJitZbb(a, word, zbb, rv32);
                a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
                return;
            }
            if (rv32)
            {
                EmitJitPlain32(a, word, pc);
                a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
                return;
            }
            uint rs1 = (word >> 15) & 31u;
            uint rs2 = (word >> 20) & 31u;
            uint f3 = (word >> 12) & 7u;
            uint f7 = word >> 25;
            int imm = (int)word >> 20;
            switch (word & 0x7Fu)
            {
                case 0x37u:                                             // LUI: sign-extended imm << 12
                    a.mov(rax, (long)(int)(word & 0xFFFFF000u));
                    break;
                case 0x17u:                                             // AUIPC: pc + sign-extended imm << 12
                    a.mov(rax, unchecked((long)(pc + (ulong)(long)(int)(word & 0xFFFFF000u))));
                    break;
                case 0x13u:                                             // OP-IMM
                    JitLoad(a, rax, rs1);
                    switch (f3)
                    {
                        case 0u: a.add(rax, imm); break;                // ADDI
                        case 1u: a.shl(rax, (byte)((word >> 20) & 63u)); break;   // SLLI
                        case 2u: JitSetLess(a, imm, false); break;      // SLTI
                        case 3u: JitSetLess(a, imm, true); break;       // SLTIU: imm sign-extended, compared unsigned
                        case 4u: a.xor(rax, imm); break;                // XORI
                        case 5u:
                            if ((word >> 26) == 0x10u) a.sar(rax, (byte)((word >> 20) & 63u));   // SRAI
                            else a.shr(rax, (byte)((word >> 20) & 63u));                         // SRLI
                            break;
                        case 6u: a.or(rax, imm); break;                 // ORI
                        default: a.and(rax, imm); break;                // ANDI
                    }
                    break;
                case 0x1Bu:                                             // OP-IMM-32: 32-bit result, sign-extended
                    if (rs1 == 0) a.xor(eax, eax);
                    else a.mov(eax, __dword_ptr[X64Block.State + JitX(rs1)]);
                    if (f3 == 0u) a.add(eax, imm);                      // ADDIW
                    else if (f3 == 1u) a.shl(eax, (byte)((word >> 20) & 31u));       // SLLIW
                    else if (f7 == 0x20u) a.sar(eax, (byte)((word >> 20) & 31u));    // SRAIW
                    else a.shr(eax, (byte)((word >> 20) & 31u));                     // SRLIW
                    a.movsxd(rax, eax);
                    break;
                case 0x33u:                                             // OP
                    JitLoad(a, rax, rs1);
                    JitLoad(a, rcx, rs2);
                    if (f7 == 1u) EmitJitMulDiv(a, f3);
                    else
                    {
                        switch (f3)
                        {
                            case 0u: if (f7 == 0x20u) a.sub(rax, rcx); else a.add(rax, rcx); break;   // SUB, ADD
                            case 1u: a.shl(rax, cl); break;             // SLL: x86 masks the count to 6 bits, as RV64 does
                            case 2u: JitSetLess(a, false); break;       // SLT
                            case 3u: JitSetLess(a, true); break;        // SLTU
                            case 4u: a.xor(rax, rcx); break;            // XOR
                            case 5u: if (f7 == 0x20u) a.sar(rax, cl); else a.shr(rax, cl); break;     // SRA, SRL
                            case 6u: a.or(rax, rcx); break;             // OR
                            default: a.and(rax, rcx); break;            // AND
                        }
                    }
                    break;
                default:                                                // OP-32: 32-bit result, sign-extended
                    JitLoad(a, rax, rs1);
                    JitLoad(a, rcx, rs2);
                    if (f7 == 1u) EmitJitMulDiv32(a, f3);
                    else
                    {
                        switch (f3)
                        {
                            case 0u: if (f7 == 0x20u) a.sub(eax, ecx); else a.add(eax, ecx); break;   // SUBW, ADDW
                            case 1u: a.shl(eax, cl); break;             // SLLW: x86 masks to 5 bits, as RV64 does
                            default: if (f7 == 0x20u) a.sar(eax, cl); else a.shr(eax, cl); break;     // SRAW, SRLW
                        }
                        a.movsxd(rax, eax);
                    }
                    break;
            }
            a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
        }

        // An RV32 integer computation (JitKind has refused the W forms; Zbb goes to EmitJitZbb);
        // the result in rax, sign-extended. See JitRv32 for which forms need the low word.
        private static void EmitJitPlain32(X64Assembler a, uint word, ulong pc)
        {
            uint rs1 = (word >> 15) & 31u;
            uint rs2 = (word >> 20) & 31u;
            uint f3 = (word >> 12) & 7u;
            uint f7 = word >> 25;
            int imm = (int)word >> 20;
            byte shamt = (byte)((word >> 20) & 31u);
            switch (word & 0x7Fu)
            {
                case 0x37u:                                             // LUI: imm << 12, already a sign-extended word
                    a.mov(rax, (long)(int)(word & 0xFFFFF000u));
                    return;
                case 0x17u:                                             // AUIPC: the word pc + imm << 12, sign-extended
                    a.mov(rax, (long)(int)(uint)(pc + (ulong)(long)(int)(word & 0xFFFFF000u)));
                    return;
                case 0x13u:                                             // OP-IMM
                    JitLoad(a, rax, rs1);
                    switch (f3)
                    {
                        case 0u: a.add(eax, imm); a.movsxd(rax, eax); return;          // ADDI
                        case 1u: a.shl(eax, shamt); a.movsxd(rax, eax); return;        // SLLI
                        case 2u: JitSetLess(a, imm, false); return;                    // SLTI
                        case 3u: JitSetLess(a, imm, true); return;                     // SLTIU
                        case 4u: a.xor(rax, imm); return;                              // XORI
                        case 5u:
                            if (f7 == 0x20u) a.sar(eax, shamt);                        // SRAI
                            else a.shr(eax, shamt);                                    // SRLI
                            a.movsxd(rax, eax);
                            return;
                        case 6u: a.or(rax, imm); return;                               // ORI
                        default: a.and(rax, imm); return;                              // ANDI
                    }
                case 0x33u:                                             // OP
                    JitLoad(a, rax, rs1);
                    JitLoad(a, rcx, rs2);
                    if (f7 == 1u)
                    {
                        EmitJitMulDivRv32(a, f3);
                        return;
                    }
                    switch (f3)
                    {
                        case 0u:                                                       // SUB, ADD
                            if (f7 == 0x20u) a.sub(eax, ecx); else a.add(eax, ecx);
                            a.movsxd(rax, eax);
                            return;
                        case 1u: a.shl(eax, cl); a.movsxd(rax, eax); return;           // SLL: count masked to 5 bits
                        case 2u: JitSetLess(a, false); return;                         // SLT
                        case 3u: JitSetLess(a, true); return;                          // SLTU
                        case 4u: a.xor(rax, rcx); return;                              // XOR
                        case 5u:                                                       // SRA, SRL
                            if (f7 == 0x20u) a.sar(eax, cl); else a.shr(eax, cl);
                            a.movsxd(rax, eax);
                            return;
                        case 6u: a.or(rax, rcx); return;                               // OR
                        default: a.and(rax, rcx); return;                              // AND
                    }
                default:
                    throw new InvalidOperationException($"0x{word:X8} is not an RV32 instruction the translator takes");
            }
        }

        // RV32 MUL, MULH, MULHSU, MULHU, DIV, DIVU, REM, REMU on rax (rs1) and rcx (rs2), both
        // sign-extended words; the result in rax, sign-extended (Rv32 in Xlen.cs). The high
        // products come from the full product of the two words, which fits in 64 bits: signed by
        // signed and signed by unsigned in a signed 64-bit number, unsigned by unsigned in an
        // unsigned one, whose low 64 bits IMUL gives exactly.
        private static void EmitJitMulDivRv32(X64Assembler a, uint f3)
        {
            switch (f3)
            {
                case 0u:                                                // MUL: the low word
                    a.imul(eax, ecx);
                    a.movsxd(rax, eax);
                    return;
                case 1u:                                                // MULH: signed x signed, the high word
                    a.imul(rax, rcx);
                    a.sar(rax, 32);
                    return;
                case 2u:                                                // MULHSU: signed rs1 x unsigned rs2
                    a.mov(ecx, ecx);
                    a.imul(rax, rcx);
                    a.sar(rax, 32);
                    return;
                case 3u:                                                // MULHU: unsigned x unsigned
                    a.mov(eax, eax);
                    a.mov(ecx, ecx);
                    a.imul(rax, rcx);
                    a.shr(rax, 32);
                    a.movsxd(rax, eax);
                    return;
                default:                                                // DIV, DIVU, REM, REMU: as the W forms
                    EmitJitMulDiv32(a, f3);
                    return;
            }
        }

        // MUL, MULH, MULHSU, MULHU, DIV, DIVU, REM, REMU on rax (rs1) and rcx (rs2); result in rax.
        // Division by zero and the one signed overflow give the M extension's fixed results and
        // never reach IDIV or DIV, which would fault.
        private static void EmitJitMulDiv(X64Assembler a, uint f3)
        {
            switch (f3)
            {
                case 0u: a.imul(rax, rcx); return;                      // MUL: low 64 bits
                case 1u: a.imul(rcx); a.mov(rax, rdx); return;          // MULH: high, signed x signed
                case 2u:                                                // MULHSU: high, signed rs1 x unsigned rs2
                    // high(signed a * unsigned b) = high(unsigned a * b) - (a < 0 ? b : 0)
                    a.mov(r8, rax);
                    a.mul(rcx);
                    a.sar(r8, 63);
                    a.and(r8, rcx);
                    a.sub(rdx, r8);
                    a.mov(rax, rdx);
                    return;
                case 3u: a.mul(rcx); a.mov(rax, rdx); return;           // MULHU: high, unsigned
            }
            X64Label done = a.CreateLabel();
            X64Label zero = a.CreateLabel();
            bool signed = f3 == 4u || f3 == 6u;
            bool remainder = f3 >= 6u;
            a.test(rcx, rcx);
            // By zero: REM and REMU give rs1, already in rax; DIV and DIVU give all ones.
            a.je(remainder ? done : zero);
            if (signed)
            {
                X64Label divide = a.CreateLabel();
                a.cmp(rcx, -1);
                a.jne(divide);
                // rs2 = -1: DIV is -rs1 (wrapping, so the most negative stays itself), REM is 0.
                if (remainder) a.xor(eax, eax);
                else a.neg(rax);
                a.jmp(done);
                a.Label(ref divide);
                a.cqo();
                a.idiv(rcx);
            }
            else
            {
                a.xor(edx, edx);
                a.div(rcx);
            }
            if (remainder)
            {
                a.mov(rax, rdx);
            }
            else
            {
                a.jmp(done);
                a.Label(ref zero);
                a.mov(rax, -1L);
            }
            a.Label(ref done);
        }

        // MULW, DIVW, DIVUW, REMW, REMUW on eax (rs1) and ecx (rs2); 32-bit result sign-extended
        // into rax. The OP-32 M encodings with funct3 1 to 3 do not exist (JitKind refuses them).
        private static void EmitJitMulDiv32(X64Assembler a, uint f3)
        {
            if (f3 == 0u)
            {
                a.imul(eax, ecx);                                       // MULW
                a.movsxd(rax, eax);
                return;
            }
            X64Label done = a.CreateLabel();
            X64Label zero = a.CreateLabel();
            bool signed = f3 == 4u || f3 == 6u;
            bool remainder = f3 >= 6u;
            a.test(ecx, ecx);
            // By zero: REMW and REMUW give rs1's low 32 bits, already in eax; DIVW and DIVUW give
            // all ones.
            a.je(remainder ? done : zero);
            if (signed)
            {
                X64Label divide = a.CreateLabel();
                a.cmp(ecx, -1);
                a.jne(divide);
                // rs2 = -1: DIVW is -rs1 in 32 bits (the most negative stays itself), REMW is 0.
                if (remainder) a.xor(eax, eax);
                else a.neg(eax);
                a.jmp(done);
                a.Label(ref divide);
                a.cdq();
                a.idiv(ecx);
            }
            else
            {
                a.xor(edx, edx);
                a.div(ecx);
            }
            if (remainder)
            {
                a.mov(eax, edx);
            }
            else
            {
                a.jmp(done);
                a.Label(ref zero);
                a.mov(eax, -1);
            }
            a.Label(ref done);
            a.movsxd(rax, eax);
        }

        // A conditional branch: to its label when the target is in the block, else out of it. On
        // RV32 the 64-bit compare of the sign-extended words is the 32-bit one (JitRv32).
        private static void EmitJitBranch(X64Block block, X64Label[] labels, uint word, ulong pc, int target, bool rv32)
        {
            X64Assembler a = block.Asm;
            uint rs1 = (word >> 15) & 31u;
            uint rs2 = (word >> 20) & 31u;
            JitLoad(a, rax, rs1);
            if (rs2 == 0) a.test(rax, rax);
            else a.cmp(rax, __qword_ptr[X64Block.State + JitX(rs2)]);
            X64Label to = target >= 0 ? labels[target] : JitLeave(block, pc, JitPcOf(pc + (ulong)(long)BImmediate(word), rv32));
            switch ((word >> 12) & 7u)
            {
                case 0u: a.je(to); break;                               // BEQ
                case 1u: a.jne(to); break;                              // BNE
                case 4u: a.jl(to); break;                               // BLT
                case 5u: a.jge(to); break;                              // BGE
                case 6u: a.jb(to); break;                               // BLTU
                default: a.jae(to); break;                              // BGEU
            }
        }

        // JAL: rd = the next instruction's PC, then to the target. On RV32 the link is
        // sign-extended and the target cut to 32 bits (JitRv32).
        private static void EmitJitJump(X64Block block, X64Label[] labels, uint word, ulong pc, int length, int target, bool rv32)
        {
            X64Assembler a = block.Asm;
            uint rd = (word >> 7) & 31u;
            if (rd != 0)
            {
                a.mov(rax, JitLink(pc + (ulong)length, rv32));
                a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
            }
            a.jmp(target >= 0 ? labels[target] : JitLeave(block, pc, JitPcOf(pc + (ulong)(long)JImmediate(word), rv32)));
        }

        // A link address as rd gets it: sign-extended from 32 bits on RV32 (Rv32.Fix).
        private static long JitLink(ulong next, bool rv32) => rv32 ? (long)(int)(uint)next : unchecked((long)next);

        // JALR: target = (rs1 + imm) with bit 0 cleared, read before rd is written (rd may be rs1);
        // rd = the next instruction's PC; then on into the block at the target in the same call
        // when its page is in the fetch table and it has code (X64Block.ChainIndirect), else leave
        // with PC at the target. The same checks as going on into another page (JitLeave). The
        // target needs no alignment check: JALR is translated only with C, where bit 0 cleared is
        // aligned enough. Measured 2026-11-01 on the first 8 billion desktop-boot instructions:
        // 118 million of the 191.5 million calls to generated code ended at a JALR, 110.7 million
        // of them with a block with code at the target.
        //
        // On RV32 the target is cut to 32 bits (writing eax clears bits 63:32) and the link is
        // sign-extended (JitRv32).
        private static void EmitJitIndirect(X64Block block, uint word, ulong pc, int length, bool rv32)
        {
            X64Assembler a = block.Asm;
            uint rd = (word >> 7) & 31u;
            uint rs1 = (word >> 15) & 31u;
            JitLoad(a, rax, rs1);
            if (rv32)
            {
                a.add(eax, (int)word >> 20);
                a.and(eax, -2);
            }
            else
            {
                a.add(rax, (int)word >> 20);
                a.and(rax, -2);
            }
            if (rd != 0)
            {
                a.mov(rcx, JitLink(pc + (ulong)length, rv32));
                a.mov(__qword_ptr[X64Block.State + JitX(rd)], rcx);
            }
            block.ChainIndirect(rax);
        }

        // rax < rcx (signed or unsigned) as 0 or 1 in rax.
        private static void JitSetLess(X64Assembler a, bool unsigned)
        {
            a.cmp(rax, rcx);
            if (unsigned) a.setb(al);
            else a.setl(al);
            a.movzx(eax, al);
        }

        // rax < sign-extended imm (signed or unsigned) as 0 or 1 in rax.
        private static void JitSetLess(X64Assembler a, int imm, bool unsigned)
        {
            a.cmp(rax, imm);
            if (unsigned) a.setb(al);
            else a.setl(al);
            a.movzx(eax, al);
        }

        // An integer load or store straight in the RAM array, through the JIT's page table for its
        // kind (JitMemoryTables). The address is x[rs1] plus the offset. An access that runs past
        // the end of its 4 KiB page, or whose page is not in the table, goes to miss with nothing
        // done, and the hart then makes the access its own way (an access split over two pages,
        // a device, a page fault or a PMP refusal). A hit is an access the hart would make
        // straight in the array with no other check, so it is the same access. A load with
        // rd = x0 still looks its page up, so no fault is lost.
        //
        // A misaligned access inside one page is made here as one host access. The hart makes it
        // one byte at a time (MemoryAccess.ReadMisaligned / WriteMisaligned), each byte
        // translated and PMP-checked on its own; a table entry means every access of its kind
        // anywhere in the page goes straight to the array with no other check, so every one of
        // those bytes would, and the bytes read or written are the same. The spec does not make
        // a misaligned access atomic (Vol I, "Load and Store Instructions"), so neither way
        // promises more than the other. Measured 2026-11-01 on the first 2 billion instructions
        // of the Debian desktop boot: the kernel's copy loop loads and stores misaligned
        // doublewords, and leaving the block at each one was 1.2 million of the 8.1 million
        // calls that ran nothing.
        //
        // rax: the address, then the host address; rcx: the offset in the page, then the page
        // number plus 1, then the value stored; rdx: the table entry; r8: the table. On RV32 the
        // address is cut to 32 bits, as the hart's LoadAddress and StoreAddress cut it, and the
        // value loaded by LW is sign-extended as on RV64 (JitRv32).
        private static void EmitJitMemory(X64Block block, JitMemoryTables tables, ulong context, uint word, X64Label miss, bool rv32)
        {
            if ((word & 0x7Fu) == 0x2Fu)
            {
                EmitJitAtomic(block, tables, context, word, miss, rv32);
                return;
            }
            X64Assembler a = block.Asm;
            bool store = (word & 0x7Fu) == 0x23u;
            uint f3 = (word >> 12) & 7u;
            int size = 1 << (int)(f3 & 3u);
            int imm = store ? (((int)word >> 25) << 5) | (int)((word >> 7) & 31u) : (int)word >> 20;
            // The tables of the block's own mode: the block runs only in that mode (its key).
            JitPageTable table = store ? tables.StoresFor(context) : tables.LoadsFor(context);

            JitLoad(a, rax, (word >> 15) & 31u);
            if (imm != 0) a.add(rax, imm);
            if (rv32) a.mov(eax, eax);                                  // the address is 32 bits
            if (size > 1)
            {
                a.mov(ecx, eax);
                a.and(ecx, 0xFFF);
                a.cmp(ecx, 0x1000 - size);
                a.ja(miss);                                             // runs into the next page
            }
            a.mov(rcx, rax);
            a.shr(rcx, 12);
            a.mov(edx, ecx);
            a.and(edx, (int)table.SlotMask);
            a.shl(edx, 4);                                              // JitPageTable.EntryBytes
            a.mov(r8, (long)table.Address);
            a.add(rdx, r8);
            a.inc(rcx);
            a.cmp(rcx, __qword_ptr[rdx + JitPageTable.TagOffset]);
            a.jne(miss);
            a.and(eax, 0xFFF);                                          // the offset in the page; clears bits 63:32 too
            a.add(rax, __qword_ptr[rdx + JitPageTable.RamOffset]);
            a.add(rax, __qword_ptr[X64Block.State + s_jitRamBase]);

            if (store)
            {
                JitLoad(a, rcx, (word >> 20) & 31u);
                switch (f3)
                {
                    case 0u: a.mov(__byte_ptr[rax], cl); break;         // SB
                    case 1u: a.mov(__word_ptr[rax], cx); break;         // SH
                    case 2u: a.mov(__dword_ptr[rax], ecx); break;       // SW
                    default: a.mov(__qword_ptr[rax], rcx); break;       // SD
                }
                return;
            }
            switch (f3)
            {
                case 0u: a.movsx(rax, __byte_ptr[rax]); break;          // LB
                case 1u: a.movsx(rax, __word_ptr[rax]); break;          // LH
                case 2u: a.movsxd(rax, __dword_ptr[rax]); break;        // LW
                case 3u: a.mov(rax, __qword_ptr[rax]); break;           // LD
                case 4u: a.movzx(eax, __byte_ptr[rax]); break;          // LBU
                case 5u: a.movzx(eax, __word_ptr[rax]); break;          // LHU
                default: a.mov(eax, __dword_ptr[rax]); break;           // LWU
            }
            uint rd = (word >> 7) & 31u;
            if (rd != 0) a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
        }

        // An LR, SC or AMO (W or D) straight in the RAM array, as Instructions/Atomic.cs makes it.
        // The address is x[rs1], with no offset. A misaligned address goes to miss, so the hart
        // raises address-misaligned itself (MemoryAccess.TranslateAtomic); an aligned one lies in
        // one page. LR uses the load table (it faults as a load); SC and the AMOs use the store
        // table: a store entry means the page takes stores straight in the array with no other
        // check, and so loads too, since neither a PTE (W without R is reserved and faults) nor a
        // PMP entry (this hart clears W when R is 0) gives W without R. The hart's only other work
        // for an atomic on RAM is ending its decoded run after it, which generated code does not
        // need. Triggers need nothing here: the tables are filled only while none is armed
        // (JitMemoryTables.Current). This hart is the only one and runs on one thread, so the
        // read and write of an AMO need no host lock: nothing else touches RAM between them.
        //
        // The reservation is kept by physical address, as LR in the hart keeps it, so LR and SC
        // here and in the hart see the same one: the page's RAM offset plus JitRamStart. aq and
        // rl change nothing, as in the hart.
        //
        // rax: the address, then its RAM offset, then the host address; rcx: the physical address,
        // then x[rs2] and the value written; rdx: the table entry, then the old value; r8: the
        // table, then the reservation's start. On RV32 (only the W forms) the address is cut to 32
        // bits, as in Instructions/Atomic.cs.
        private static void EmitJitAtomic(X64Block block, JitMemoryTables tables, ulong context, uint word, X64Label miss, bool rv32)
        {
            X64Assembler a = block.Asm;
            uint f5 = word >> 27;
            bool doubleword = ((word >> 12) & 7u) == 3u;
            int size = doubleword ? 8 : 4;
            uint rd = (word >> 7) & 31u;
            uint rs2 = (word >> 20) & 31u;
            JitPageTable table = f5 == 2u ? tables.LoadsFor(context) : tables.StoresFor(context);

            JitLoad(a, rax, (word >> 15) & 31u);
            if (rv32) a.mov(eax, eax);                                  // the address is 32 bits
            a.test(eax, size - 1);
            a.jnz(miss);                                                // misaligned: the hart traps
            a.mov(rcx, rax);
            a.shr(rcx, 12);
            a.mov(edx, ecx);
            a.and(edx, (int)table.SlotMask);
            a.shl(edx, 4);                                              // JitPageTable.EntryBytes
            a.mov(r8, (long)table.Address);
            a.add(rdx, r8);
            a.inc(rcx);
            a.cmp(rcx, __qword_ptr[rdx + JitPageTable.TagOffset]);
            a.jne(miss);
            a.and(eax, 0xFFF);                                          // the offset in the page; clears bits 63:32 too
            a.add(rax, __qword_ptr[rdx + JitPageTable.RamOffset]);
            a.mov(rcx, rax);
            a.add(rcx, __qword_ptr[X64Block.State + s_jitRamStart]);    // the physical address
            a.add(rax, __qword_ptr[X64Block.State + s_jitRamBase]);

            if (f5 == 2u)
            {
                // LR: the reservation covers the bytes read.
                a.mov(__qword_ptr[X64Block.State + s_jitReservationAddress], rcx);
                a.mov(__byte_ptr[X64Block.State + s_jitReservationSize], (byte)size);
                if (doubleword) a.mov(rax, __qword_ptr[rax]);
                else a.movsxd(rax, __dword_ptr[rax]);
                if (rd != 0) a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
                return;
            }

            if (f5 == 3u)
            {
                // SC: stores only when the reservation covers every byte, and always drops it;
                // rd = 0 on success, 1 on failure. A failed SC to RAM does nothing else.
                X64Label fail = a.CreateLabel();
                X64Label done = a.CreateLabel();
                a.movzx(edx, __byte_ptr[X64Block.State + s_jitReservationSize]);
                a.mov(__byte_ptr[X64Block.State + s_jitReservationSize], 0);
                a.test(edx, edx);
                a.jz(fail);
                a.mov(r8, __qword_ptr[X64Block.State + s_jitReservationAddress]);
                a.cmp(rcx, r8);
                a.jb(fail);                                             // starts before the reservation
                a.add(rcx, size);
                a.add(rdx, r8);
                a.cmp(rcx, rdx);
                a.ja(fail);                                             // ends after it
                JitLoad(a, rcx, rs2);
                if (doubleword) a.mov(__qword_ptr[rax], rcx);
                else a.mov(__dword_ptr[rax], ecx);
                a.xor(eax, eax);
                a.jmp(done);
                a.Label(ref fail);
                a.mov(eax, 1);
                a.Label(ref done);
                if (rd != 0) a.mov(__qword_ptr[X64Block.State + JitX(rd)], rax);
                return;
            }

            // An AMO: rd gets the old value (a word sign-extended), memory the new one, made from
            // the old value and x[rs2] (the low word of each for W). min and max compare signed,
            // minu and maxu unsigned; the result is the old value when it wins, else x[rs2].
            JitLoad(a, rcx, rs2);
            if (doubleword) a.mov(rdx, __qword_ptr[rax]);
            else a.mov(edx, __dword_ptr[rax]);
            switch (f5)
            {
                case 0x00u:                                             // AMOADD
                    if (doubleword) a.add(rcx, rdx); else a.add(ecx, edx);
                    break;
                case 0x01u:                                             // AMOSWAP: x[rs2] as it is
                    break;
                case 0x04u:                                             // AMOXOR
                    if (doubleword) a.xor(rcx, rdx); else a.xor(ecx, edx);
                    break;
                case 0x08u:                                             // AMOOR
                    if (doubleword) a.or(rcx, rdx); else a.or(ecx, edx);
                    break;
                case 0x0Cu:                                             // AMOAND
                    if (doubleword) a.and(rcx, rdx); else a.and(ecx, edx);
                    break;
                case 0x10u:                                             // AMOMIN
                    if (doubleword) { a.cmp(rdx, rcx); a.cmovl(rcx, rdx); } else { a.cmp(edx, ecx); a.cmovl(ecx, edx); }
                    break;
                case 0x14u:                                             // AMOMAX
                    if (doubleword) { a.cmp(rdx, rcx); a.cmovg(rcx, rdx); } else { a.cmp(edx, ecx); a.cmovg(ecx, edx); }
                    break;
                case 0x18u:                                             // AMOMINU
                    if (doubleword) { a.cmp(rdx, rcx); a.cmovb(rcx, rdx); } else { a.cmp(edx, ecx); a.cmovb(ecx, edx); }
                    break;
                case 0x1Cu:                                             // AMOMAXU
                    if (doubleword) { a.cmp(rdx, rcx); a.cmova(rcx, rdx); } else { a.cmp(edx, ecx); a.cmova(ecx, edx); }
                    break;
                default:
                    throw new InvalidOperationException($"0x{word:X8} is not an AMO the decoder accepts");
            }
            if (doubleword) a.mov(__qword_ptr[rax], rcx);
            else a.mov(__dword_ptr[rax], ecx);
            if (rd == 0) return;
            if (!doubleword) a.movsxd(rdx, edx);
            a.mov(__qword_ptr[X64Block.State + JitX(rd)], rdx);
        }

        // x[r] into a host register; x0 is always zero.
        private static void JitLoad(X64Assembler a, X64Reg64 into, uint r)
        {
            if (r == 0) a.xor(into, into);
            else a.mov(into, __qword_ptr[X64Block.State + JitX(r)]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int JitX(uint r) => s_jitX0 + (int)r * 8;

        private static long BImmediate(uint word)
        {
            int imm = (int)(((word >> 31) & 1u) << 12 | ((word >> 7) & 1u) << 11 | ((word >> 25) & 0x3Fu) << 5 | ((word >> 8) & 0xFu) << 1);
            return (imm << 19) >> 19;
        }

        private static long JImmediate(uint word)
        {
            int imm = (int)(((word >> 31) & 1u) << 20 | ((word >> 12) & 0xFFu) << 12 | ((word >> 20) & 1u) << 11 | ((word >> 21) & 0x3FFu) << 1);
            return (imm << 11) >> 11;
        }

        // The byte offset in CpuStateRiscV of x0 (which 0), PC (1), JitRamBase (2), JitPage (3),
        // JitChains (4), JitStop (5), JitRamStart (6), ReservationAddress (7), ReservationSize
        // (8), JitStatus (9), JitRecheck (10), JitExitSite (11) or JitNotRun (12). Generated code reaches
        // the registers as x0 + 8 * r, so x1 to x31 must follow x0 with no gap; checked here, once.
        private static int JitFieldOffset(int which)
        {
            CpuStateRiscV probe = default;
            ref byte start = ref Unsafe.As<CpuStateRiscV, byte>(ref probe);
            int x0 = (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.X0));
            int x31 = (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.X31));
            if (x31 - x0 != 31 * 8) throw new InvalidOperationException($"CpuStateRiscV: x31 is {x31 - x0} bytes after x0, not 248; generated code needs x0 to x31 in one row");
            if (which == 0) return x0;
            if (which == 1) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.PC));
            if (which == 2) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<nint, byte>(ref probe.JitRamBase));
            if (which == 3) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<nint, byte>(ref probe.JitPage));
            if (which == 4) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<long, byte>(ref probe.JitChains));
            if (which == 6) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.JitRamStart));
            if (which == 7) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<ulong, byte>(ref probe.ReservationAddress));
            if (which == 8) return (int)Unsafe.ByteOffset(ref start, ref probe.ReservationSize);
            if (which == 9) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<nint, byte>(ref probe.JitStatus));
            if (which == 10) return (int)Unsafe.ByteOffset(ref start, ref probe.JitRecheck);
            if (which == 11) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<int, byte>(ref probe.JitExitSite));
            if (which == 12) return (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<int, byte>(ref probe.JitNotRun));
            return (int)Unsafe.ByteOffset(ref start, ref probe.JitStop);
        }
    }
}
