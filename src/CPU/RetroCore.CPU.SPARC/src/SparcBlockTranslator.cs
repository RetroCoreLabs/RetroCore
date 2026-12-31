//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   The SPARC Architecture Manual, Version 8 (SPARC International, 1992): Appendix B for what each
//     instruction does, Appendix F for the instruction words.
//   AMD64 Architecture Programmer's Manual, Volume 3, publication 24594: the flags each x86
//     instruction sets, LAHF, SAHF and SETcc.
//

using System;
using RetroCore.NativeCode;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Makes x86-64 code from one 32-byte block of SPARC V8 instructions.
/// </summary>
/// <remarks>
/// <para>
/// The registers while generated code runs: rbx the CPU state, rbp the context
/// (<see cref="SparcJitContext"/>), r12 the address of r8 (%o0) in the register file, r13 that of
/// r24 (%i0), r14d the condition codes as LAHF and SETO give them, r15d the instructions still
/// allowed, r8 to r11 the counts of loads and stores, the call log's end and the annulled slots,
/// edi the address the CPU goes to while a delay slot runs. rax, rcx, rdx and rsi hold values
/// inside one instruction only. The guest's integer registers stay in the state.
/// </para>
/// <para>
/// Each word that can be translated has an entry. The entry takes the instructions up to the next
/// change of flow off the budget and leaves when there are too few; so between two entries nothing
/// has to be counted. Code that leaves in the middle gives back what it did not run.
/// </para>
/// <para>
/// An instruction that cannot be finished here (a load that misses the window, a trap, a privileged
/// instruction) leaves before it has changed anything, with PC and nPC at that instruction: the
/// CPU's own routine then runs it from the start, traps included.
/// </para>
/// </remarks>
internal sealed class SparcBlockTranslator
{
    /// <summary>The instruction words of a block.</summary>
    public const int WordsPerBlock = 8;

    private const int BlockBytes = WordsPerBlock * 4;

    // What the translator does with a word.
    private enum Kind
    {
        // Left to the CPU's own routine.
        None,
        // Goes on at the next word.
        Plain,
        // Changes the flow after its delay slot.
        Transfer,
    }

    // An exit in the cold part of the block: the budget it gives back and where the CPU stands.
    private struct PendingExit
    {
        public X64Label Label;
        public uint PC;
        // Only when Sequential and Dynamic are false.
        public uint NPC;
        // nPC is PC + 4.
        public bool Sequential;
        // nPC is in edi.
        public bool Dynamic;
        public int GiveBack;
        // Of the instructions noted for the debugger, those that do not run.
        public int NotRun;
        public SparcJitExit Reason;
    }

    private readonly SparcJitLayout _layout;
    private readonly X64Assembler _a = new X64Assembler();
    private readonly Kind[] _kinds = new Kind[WordsPerBlock];
    // The instructions from a word to the next change of flow, that one and its delay slot included.
    private readonly int[] _charges = new int[WordsPerBlock];
    // As _charges, but only what is noted at the word: a delay slot in the next block notes itself, and one that is
    // annulled always is not run.
    private readonly int[] _noted = new int[WordsPerBlock];
    private readonly X64Label[] _bodies = new X64Label[WordsPerBlock];
    private readonly X64Label[] _entries = new X64Label[WordsPerBlock + 1];
    private readonly uint[] _words = new uint[WordsPerBlock];
    private PendingExit[] _exits = new PendingExit[64];
    private int _exitCount;
    private uint _address;
    private uint _supervisor;
    // True while the x86 flags hold the guest's condition codes.
    private bool _flagsLive;
    private X64Label _notInWindow;
    private bool _notInWindowUsed;

    // The delay slot now being written, for the exits inside it.
    private uint _here;
    private uint _hereNext;
    private bool _hereDynamic;
    private bool _hereSequential;
    private int _hereGiveBack;
    private int _hereNotRun;

    /// <summary>
    /// Writes the notes for the debugger's list of the last instructions (<see cref="CPU.Base.RecentInstructions"/>), or
    /// null while no client is connected: the code then has nothing of it.
    /// </summary>
    public X64InstructionNotes? Notes;

    /// <summary>
    /// Creates a translator.
    /// </summary>
    /// <param name="layout">
    /// Where generated code finds the CPU's state and the windows.
    /// </param>
    public SparcBlockTranslator(SparcJitLayout layout)
    {
        _layout = layout;
    }

    /// <summary>
    /// Makes the code of one block.
    /// </summary>
    /// <param name="address">
    /// The virtual address of the block's first word.
    /// </param>
    /// <param name="supervisor">
    /// 1 when the block runs in supervisor mode.
    /// </param>
    /// <param name="words">
    /// Its eight instruction words.
    /// </param>
    /// <param name="offsets">
    /// Gets for each word, and for the delay slot entry behind them, where its code starts in the
    /// bytes, or -1 when the word has none.
    /// </param>
    /// <returns>
    /// The code, which runs at any address; empty when no word could be translated.
    /// </returns>
    public byte[] Translate(uint address, uint supervisor, ReadOnlySpan<uint> words, Span<int> offsets)
    {
        X64Assembler a = _a;
        a.Reset();
        _address = address;
        _supervisor = supervisor;
        _exitCount = 0;
        _notInWindowUsed = false;
        words.CopyTo(_words);
        bool any = false;
        for (int w = WordsPerBlock - 1; w >= 0; w--)
        {
            _kinds[w] = Classify(_words[w]);
            any |= _kinds[w] != Kind.None;
            _charges[w] = _kinds[w] switch
            {
                Kind.None => 0,
                Kind.Transfer => 2,
                _ => w + 1 < WordsPerBlock ? 1 + _charges[w + 1] : 1,
            };
            _noted[w] = _kinds[w] switch
            {
                Kind.None => 0,
                Kind.Transfer => w + 1 < WordsPerBlock && !NeverRunsSlot(_words[w]) ? 2 : 1,
                _ => w + 1 < WordsPerBlock ? 1 + _noted[w + 1] : 1,
            };
        }
        offsets.Fill(-1);
        if (!any) return Array.Empty<byte>();

        for (int w = 0; w < WordsPerBlock; w++)
        {
            _bodies[w] = a.CreateLabel();
            _entries[w] = a.CreateLabel();
        }
        _entries[SparcJitBlock.SlotEntry] = a.CreateLabel();
        _notInWindow = a.CreateLabel();

        _flagsLive = false;
        for (int w = 0; w < WordsPerBlock; w++)
        {
            if (_kinds[w] == Kind.None) continue;
            bool reached = w > 0 && _kinds[w - 1] == Kind.Plain;
            bool wantsFlags = WantsFlags(_words[w]);
            if (reached)
            {
                if (wantsFlags && !_flagsLive) RestoreFlags();
            }
            else
            {
                WriteEntry(w);
            }
            a.Label(ref _bodies[w]);
            _flagsLive = wantsFlags;
            uint pc = address + ((uint)w * 4);
            if (_kinds[w] == Kind.Transfer)
            {
                WriteTransfer(w, pc);
                _flagsLive = false;
                continue;
            }
            _here = pc;
            _hereSequential = true;
            _hereDynamic = false;
            _hereGiveBack = _charges[w];
            _hereNotRun = _noted[w];
            WritePlain(_words[w]);
            if (w + 1 == WordsPerBlock) GoTo(address + BlockBytes);
            else if (_kinds[w + 1] == Kind.None) LeaveAt(pc + 4, 0, SparcJitExit.Instruction);
        }

        // The entries of words other code runs into are out of its way.
        for (int w = 1; w < WordsPerBlock; w++)
        {
            if (_kinds[w] == Kind.None || _kinds[w - 1] != Kind.Plain) continue;
            WriteEntry(w);
            a.jmp(_bodies[w]);
        }
        if (_kinds[0] == Kind.Plain) WriteSlotEntry();
        WriteExits();

        byte[] code = a.Assemble();
        for (int w = 0; w < WordsPerBlock; w++)
        {
            if (_kinds[w] != Kind.None) offsets[w] = a.OffsetOf(_entries[w]);
        }
        if (_kinds[0] == Kind.Plain) offsets[SparcJitBlock.SlotEntry] = a.OffsetOf(_entries[SparcJitBlock.SlotEntry]);
        return code;
    }

    #region Which instructions

    // The instruction words of Version 8, Appendix F, Tables F-1 to F-4.
    private static Kind Classify(uint instruction)
    {
        uint op = instruction >> 30;
        if (op == 1) return Kind.Transfer;                                                  // CALL
        if (op == 0)
        {
            uint op2 = (instruction >> 22) & 7;
            return op2 == 4 ? Kind.Plain : op2 == 2 ? Kind.Transfer : Kind.None;            // SETHI, Bicc
        }
        uint op3 = (instruction >> 19) & 0x3F;
        if (op == 3)
        {
            // LD, LDUB, LDUH, LDD, ST, STB, STH, STD, LDSB, LDSH.
            return op3 <= 7 || op3 == 9 || op3 == 0x0A ? Kind.Plain : Kind.None;
        }
        switch (op3)
        {
            case 0x00: case 0x01: case 0x02: case 0x03: case 0x04: case 0x05: case 0x06: case 0x07:
            case 0x08: case 0x0A: case 0x0B: case 0x0C:
            case 0x10: case 0x11: case 0x12: case 0x13: case 0x14: case 0x15: case 0x16: case 0x17:
            case 0x18: case 0x1A: case 0x1B:
            case 0x25: case 0x26: case 0x27:
            case 0x3C: case 0x3D:
                return Kind.Plain;
            // RDY and WRY; the other ancillary state registers are the routine's.
            case 0x28:
                return ((instruction >> 14) & 31) == 0 ? Kind.Plain : Kind.None;
            case 0x30:
                return ((instruction >> 25) & 31) == 0 ? Kind.Plain : Kind.None;
            case 0x38:
                return Kind.Transfer;                                                       // JMPL
            default:
                // SUBXcc, the tagged and multiply-step instructions, divide, the state registers,
                // floating point, traps, FLUSH: the routine's.
                return Kind.None;
        }
    }

    // Bicc on anything but "always" and "never" tests the x86 flags.
    private static bool WantsFlags(uint instruction)
        => (instruction >> 30) == 0 && ((instruction >> 22) & 7) == 2 && ((instruction >> 25) & 7) != 0;

    // BA and BN with the annul bit (B.21).
    private static bool NeverRunsSlot(uint instruction)
        => (instruction >> 30) == 0 && ((instruction >> 22) & 7) == 2 && ((instruction >> 25) & 7) == 0 && (instruction & (1u << 29)) != 0;

    #endregion

    #region Entries, exits and the way to other blocks

    private void WriteEntry(int w)
    {
        X64Assembler a = _a;
        X64Label exit = NewExit(_address + ((uint)w * 4), 0, sequential: true, dynamic: false, _charges[w], 0, SparcJitExit.Budget);
        a.Label(ref _entries[w]);
        a.sub(r15d, _charges[w]);
        a.jl(exit);
        Note(w, _noted[w]);
        if (WantsFlags(_words[w])) RestoreFlags();
    }

    // Notes the instructions from a word on. Only a BA,a can come back to itself with nothing run in between: its delay
    // slot is never run.
    private void Note(int w, int count)
        => Notes?.Write(_a, CPU.Base.RecentInstructions.Record(_address + ((uint)w * 4), count), unlessNewest: count == 1 && NeverRunsSlot(_words[w]));

    // The block's first word as the delay slot of a branch in the last word of another block. The
    // branch's target is in edi.
    private void WriteSlotEntry()
    {
        X64Assembler a = _a;
        X64Label exit = NewExit(_address, 0, sequential: false, dynamic: true, 1, 0, SparcJitExit.Budget);
        a.Label(ref _entries[SparcJitBlock.SlotEntry]);
        a.sub(r15d, 1);
        a.jl(exit);
        Note(0, 1);
        _flagsLive = false;
        _here = _address;
        _hereSequential = false;
        _hereDynamic = true;
        _hereGiveBack = 1;
        _hereNotRun = 1;
        WritePlain(_words[0]);
        a.jmp(__qword_ptr[rbp + _layout.Transfer]);
    }

    private X64Label NewExit(uint pc, uint npc, bool sequential, bool dynamic, int giveBack, int notRun, SparcJitExit reason)
    {
        if (_exitCount == _exits.Length) Array.Resize(ref _exits, _exits.Length * 2);
        ref PendingExit exit = ref _exits[_exitCount++];
        exit.Label = _a.CreateLabel();
        exit.PC = pc;
        exit.NPC = npc;
        exit.Sequential = sequential;
        exit.Dynamic = dynamic;
        exit.GiveBack = giveBack;
        exit.NotRun = notRun;
        exit.Reason = reason;
        return exit.Label;
    }

    // An exit in front of the instruction now being written.
    private X64Label ExitHere() => NewExit(_here, _hereNext, _hereSequential, _hereDynamic, _hereGiveBack, _hereNotRun, SparcJitExit.Instruction);

    private void WriteExits()
    {
        X64Assembler a = _a;
        for (int i = 0; i < _exitCount; i++)
        {
            ref PendingExit exit = ref _exits[i];
            a.Label(ref exit.Label);
            WriteExit(in exit);
        }
        if (_notInWindowUsed)
        {
            a.Label(ref _notInWindow);
            a.jmp(__qword_ptr[rbp + _layout.ExitNotInWindow]);
        }
    }

    private void WriteExit(in PendingExit exit)
    {
        X64Assembler a = _a;
        if (exit.GiveBack != 0) a.add(r15d, exit.GiveBack);
        if (exit.NotRun != 0 && Notes != null) a.mov(__dword_ptr[rbp + _layout.NotRun], exit.NotRun);
        if (exit.Dynamic) a.mov(esi, edi);
        else if (!exit.Sequential) a.mov(esi, (int)exit.NPC);
        a.mov(edi, (int)exit.PC);
        a.mov(eax, (int)exit.Reason);
        a.jmp(__qword_ptr[rbp + (exit.Sequential ? _layout.ExitNext : _layout.ExitAt)]);
    }

    // Leaves for the loop with PC at an address and nPC behind it.
    private void LeaveAt(uint pc, int giveBack, SparcJitExit reason)
    {
        PendingExit exit = new PendingExit { PC = pc, Sequential = true, GiveBack = giveBack, Reason = reason };
        WriteExit(in exit);
    }

    // Goes on at an address, with nPC behind it: in this block, or in another one while the fetch
    // window holds it.
    private void GoTo(uint target)
    {
        X64Assembler a = _a;
        if (target - _address < BlockBytes)
        {
            int w = (int)(target - _address) >> 2;
            if (_kinds[w] == Kind.None) LeaveAt(target, 0, SparcJitExit.Instruction);
            else a.jmp(_entries[w]);
            return;
        }
        a.mov(edi, (int)target);
        CompareWindow(target);
        a.jne(_notInWindow);
        _notInWindowUsed = true;
        LoadBlock(target);
        a.jmp(__qword_ptr[rax + ((int)((target >> 2) & 7) * 8)]);
    }

    private void CompareWindow(uint target)
    {
        int place = (int)(target >> 5) & 127;
        _a.cmp(__dword_ptr[rbp + (_layout.FetchKeys + (place * 4))], (int)Abstractions.Cpu.InstructionWindow.Key(target, _supervisor));
    }

    private void LoadBlock(uint target)
    {
        int place = (int)(target >> 5) & 127;
        _a.mov(rax, __qword_ptr[rbp + (_layout.FetchTranslations + (place * 8))]);
    }

    #endregion

    #region Branches, calls and jumps

    // Two instructions are off the budget here: this one and its delay slot, which takes a clock
    // when it is annulled too.
    private void WriteTransfer(int w, uint pc)
    {
        X64Assembler a = _a;
        uint instruction = _words[w];
        if ((instruction >> 30) == 1)
        {
            // CALL: r15 gets PC (B.24).
            uint target = pc + (instruction << 2);
            a.mov(Reg(15), (int)pc);
            Log(pc, target);
            WriteSlot(w, target);
            return;
        }
        if ((instruction >> 30) == 2)
        {
            WriteJump(w, pc, instruction);
            return;
        }

        // Bicc (B.21). The annul bit skips the delay slot of a branch not taken, and of "always".
        int condition = (int)(instruction >> 25) & 15;
        bool annul = (instruction & (1u << 29)) != 0;
        uint to = pc + (uint)((int)(instruction << 10) >> 8);
        if (condition == 8)
        {
            if (annul) SkipSlot(to);
            else WriteSlot(w, to);
            return;
        }
        if (condition == 0)
        {
            if (annul) SkipSlot(pc + 8);
            else WriteSlot(w, pc + 8);
            return;
        }
        X64Label taken = a.CreateLabel();
        JumpIf(condition, taken);
        if (annul)
        {
            // The slot was noted with the branch. One in the next block was not.
            if (w + 1 < WordsPerBlock) Notes?.Change(a, -CPU.Base.RecentInstructions.OneInstruction);
            SkipSlot(pc + 8);
        }
        else
        {
            WriteSlot(w, pc + 8);
        }
        a.Label(ref taken);
        _flagsLive = false;
        WriteSlot(w, to);
    }

    // The x86 condition for each SPARC one (Table F-7): the flags mean the same, SF N, ZF Z, OF V,
    // CF C, and a subtraction leaves the borrow in the carry on both.
    private void JumpIf(int condition, X64Label label)
    {
        X64Assembler a = _a;
        switch (condition)
        {
            case 1: a.je(label); break;        // BE
            case 2: a.jle(label); break;       // BLE
            case 3: a.jl(label); break;        // BL
            case 4: a.jbe(label); break;       // BLEU
            case 5: a.jb(label); break;        // BCS
            case 6: a.js(label); break;        // BNEG
            case 7: a.jo(label); break;        // BVS
            case 9: a.jne(label); break;       // BNE
            case 10: a.jg(label); break;       // BG
            case 11: a.jge(label); break;      // BGE
            case 12: a.ja(label); break;       // BGU
            case 13: a.jae(label); break;      // BCC
            case 14: a.jns(label); break;      // BPOS
            case 15: a.jno(label); break;      // BVC
            default: throw new ArgumentOutOfRangeException(nameof(condition), condition, "always and never are not tested");
        }
    }

    private void SkipSlot(uint target)
    {
        _a.inc(r11);
        GoTo(target);
    }

    // The delay slot of the transfer in word w, then the way to its target.
    private void WriteSlot(int w, uint target)
    {
        X64Assembler a = _a;
        uint slot = _address + ((uint)w * 4) + 4;
        if (w + 1 == WordsPerBlock)
        {
            if (target == slot + 4)
            {
                // Not taken: the slot is an ordinary instruction of the next block.
                a.add(r15d, 1);
                GoTo(slot);
                return;
            }
            a.mov(edi, (int)target);
            GoToSlot(slot);
            return;
        }
        if (_kinds[w + 1] != Kind.Plain)
        {
            PendingExit exit = new PendingExit { PC = slot, NPC = target, GiveBack = 1, NotRun = 1, Reason = SparcJitExit.Instruction };
            WriteExit(in exit);
            return;
        }
        _here = slot;
        _hereNext = target;
        _hereSequential = false;
        _hereDynamic = false;
        _hereGiveBack = 1;
        _hereNotRun = 1;
        WritePlain(_words[w + 1]);
        GoTo(target);
    }

    // The delay slot in the first word of the next block; edi holds the target.
    private void GoToSlot(uint slot)
    {
        X64Assembler a = _a;
        a.add(r15d, 1);
        a.mov(esi, (int)slot);
        X64Label there = a.CreateLabel();
        CompareWindow(slot);
        a.je(there);
        a.jmp(__qword_ptr[rbp + _layout.ExitSlotNotInWindow]);
        a.Label(ref there);
        LoadBlock(slot);
        a.jmp(__qword_ptr[rax + (SparcJitBlock.SlotEntry * 8)]);
    }

    // JMPL (B.25): the address is worked out before rd is written, and must be that of a word.
    private void WriteJump(int w, uint pc, uint instruction)
    {
        X64Assembler a = _a;
        _here = pc;
        _hereSequential = true;
        _hereDynamic = false;
        _hereGiveBack = 2;
        _hereNotRun = _noted[w];
        LoadAddress(instruction);
        a.test(eax, 3);
        a.jnz(ExitHere());
        a.mov(edi, eax);
        int rd = (int)(instruction >> 25) & 31;
        if (rd != 0) a.mov(Reg(rd), (int)pc);
        if (SPARCCpu.IsCall(instruction))
        {
            a.mov(__dword_ptr[rbp + (r10 * 1) + SparcJitContext.LogOffset], (int)pc);
            a.mov(__dword_ptr[rbp + (r10 * 1) + (SparcJitContext.LogOffset + 4)], edi);
            a.add(r10, 8);
        }
        else if (SPARCCpu.IsReturn(instruction))
        {
            // Where the caller expects the return: behind a call that returns a structure 4 earlier
            // (SPARCCpu.ReportReturn). The instruction goes along with bit 0 set, which no address
            // of a call has.
            a.mov(__dword_ptr[rbp + (r10 * 1) + SparcJitContext.LogOffset], (int)(((instruction & 0x1FFF) << 1) | 1));
            a.mov(__dword_ptr[rbp + (r10 * 1) + (SparcJitContext.LogOffset + 4)], edi);
            a.add(r10, 8);
        }
        uint slot = pc + 4;
        if (w + 1 == WordsPerBlock)
        {
            GoToSlot(slot);
            return;
        }
        if (_kinds[w + 1] != Kind.Plain)
        {
            PendingExit exit = new PendingExit { PC = slot, Dynamic = true, GiveBack = 1, NotRun = 1, Reason = SparcJitExit.Instruction };
            WriteExit(in exit);
            return;
        }
        _here = slot;
        _hereSequential = false;
        _hereDynamic = true;
        _hereGiveBack = 1;
        _hereNotRun = 1;
        _flagsLive = false;
        WritePlain(_words[w + 1]);
        a.jmp(__qword_ptr[rbp + _layout.Transfer]);
    }

    // Notes a call for the debugger's call tracker; the loop hands the notes over in order.
    private void Log(uint pc, uint target)
    {
        X64Assembler a = _a;
        a.mov(__dword_ptr[rbp + (r10 * 1) + SparcJitContext.LogOffset], (int)pc);
        a.mov(__dword_ptr[rbp + (r10 * 1) + (SparcJitContext.LogOffset + 4)], (int)target);
        a.add(r10, 8);
    }

    #endregion

    #region Registers, operands and condition codes

    // The place of r1 to r31 of the current window (Version 8, Figure 4-1). r0 has none.
    private X64Memory Reg(int r)
    {
        if (r < 8) return __dword_ptr[rbx + (_layout.RegisterFile + (r * 4))];
        return r < 24 ? __dword_ptr[r12 + ((r - 8) * 4)] : __dword_ptr[r13 + ((r - 24) * 4)];
    }

    private void Load(X64Reg32 to, int r)
    {
        if (r == 0) _a.mov(to, 0);
        else _a.mov(to, Reg(r));
    }

    private static int Rs1(uint instruction) => (int)(instruction >> 14) & 31;

    private static int Rs2(uint instruction) => (int)instruction & 31;

    private static bool HasImmediate(uint instruction) => (instruction & (1u << 13)) != 0;

    private static int Immediate(uint instruction) => (int)(instruction << 19) >> 19;

    // The second operand: rs2, or simm13 sign-extended.
    private void LoadSecond(X64Reg32 to, uint instruction)
    {
        if (HasImmediate(instruction)) _a.mov(to, Immediate(instruction));
        else Load(to, Rs2(instruction));
    }

    // eax = r[rs1] + the second operand.
    private void LoadAddress(uint instruction)
    {
        X64Assembler a = _a;
        int rs1 = Rs1(instruction);
        if (HasImmediate(instruction))
        {
            int immediate = Immediate(instruction);
            if (rs1 == 0)
            {
                a.mov(eax, immediate);
                return;
            }
            a.mov(eax, Reg(rs1));
            if (immediate != 0) a.add(eax, immediate);
            return;
        }
        int rs2 = Rs2(instruction);
        Load(eax, rs1);
        if (rs2 != 0) a.add(eax, Reg(rs2));
    }

    // Keeps the condition codes of the x86 instruction just written. LAHF, SETO and MOV leave the
    // flags alone, so a branch behind this one can still test them.
    private void KeepFlags()
    {
        X64Assembler a = _a;
        a.lahf();
        a.seto(al);
        a.mov(r14d, eax);
        _flagsLive = true;
    }

    // Puts the kept condition codes back in the x86 flags: 1 + 7F overflows and 0 + 7F does not,
    // and SAHF then sets the others without touching the overflow flag.
    private void RestoreFlags()
    {
        X64Assembler a = _a;
        a.mov(eax, r14d);
        a.add(al, 0x7F);
        a.sahf();
        _flagsLive = true;
    }

    #endregion

    #region The instructions that go on at the next word

    private void WritePlain(uint instruction)
    {
        X64Assembler a = _a;
        int rd = (int)(instruction >> 25) & 31;
        if ((instruction >> 30) == 0)
        {
            // SETHI (B.9); with rd 0 it is NOP.
            if (rd != 0) a.mov(Reg(rd), (int)(instruction << 10));
            return;
        }
        if ((instruction >> 30) == 3)
        {
            WriteMemory(instruction, rd);
            return;
        }
        uint op3 = (instruction >> 19) & 0x3F;
        switch (op3)
        {
            case 0x25: case 0x26: case 0x27:
                WriteShift(instruction, op3, rd);
                break;
            case 0x3C: case 0x3D:
                WriteWindow(instruction, op3 == 0x3C, rd);
                break;
            case 0x28:
                if (rd == 0) break;
                a.mov(eax, __dword_ptr[rbx + _layout.Y]);
                a.mov(Reg(rd), eax);
                break;
            case 0x30:
                // WRY writes r[rs1] XOR the second operand (B.29).
                Load(eax, Rs1(instruction));
                LoadSecond(ecx, instruction);
                a.xor(eax, ecx);
                a.mov(__dword_ptr[rbx + _layout.Y], eax);
                _flagsLive = false;
                break;
            case 0x0A: case 0x0B: case 0x1A: case 0x1B:
                WriteMultiply(instruction, op3, rd);
                break;
            default:
                WriteArithmetic(instruction, op3, rd);
                break;
        }
    }

    // ADD, AND, OR, XOR, SUB, ANDN, ORN, XNOR, ADDX, SUBX; with bit 4 of op3 the forms that set the
    // condition codes. x86 sets N, Z, V and C as SPARC does for all of them: the logical ones clear
    // V and C, and NOT, which the inverted ones need for the second operand, changes no flags.
    private void WriteArithmetic(uint instruction, uint op3, int rd)
    {
        X64Assembler a = _a;
        bool setsCodes = (op3 & 0x10) != 0;
        uint operation = op3 & 0x0F;
        int rs1 = Rs1(instruction);
        // %g0 as the second operand is the constant 0.
        bool immediate = HasImmediate(instruction) || Rs2(instruction) == 0;
        int value = HasImmediate(instruction) ? Immediate(instruction) : 0;
        if (operation >= 5 && operation <= 7 && immediate)
        {
            // ANDN, ORN, XNOR with a constant are AND, OR, XOR with its complement.
            value = ~value;
            operation -= 4;
        }

        if (!setsCodes)
        {
            if (rd == 0) return;
            // MOV and CLR, written as OR with %g0 (Table A-1), and MOV of a constant.
            if (operation <= 3 && operation != 1 && immediate && rs1 == 0)
            {
                a.mov(Reg(rd), value);
                return;
            }
            if (operation == 2 && rs1 == 0 && !immediate)
            {
                a.mov(eax, Reg(Rs2(instruction)));
                a.mov(Reg(rd), eax);
                return;
            }
        }

        if (operation == 8 || operation == 0x0C)
        {
            // With the carry: BT puts bit 8 of the kept codes, LAHF's carry, in the carry flag, and
            // the MOVs before the sum leave it there.
            Load(ecx, rs1);
            if (immediate) a.mov(edx, value);
            else a.mov(edx, Reg(Rs2(instruction)));
            a.bt(r14d, 8);
            if (operation == 8) a.adc(ecx, edx);
            else a.sbb(ecx, edx);
        }
        else
        {
            if (operation >= 5 && operation <= 7)
            {
                a.mov(edx, Reg(Rs2(instruction)));
                a.not(edx);
            }
            Load(ecx, rs1);
            switch (operation)
            {
                case 0: if (immediate) a.add(ecx, value); else a.add(ecx, Reg(Rs2(instruction))); break;
                case 1: if (immediate) a.and(ecx, value); else a.and(ecx, Reg(Rs2(instruction))); break;
                case 2: if (immediate) a.or(ecx, value); else a.or(ecx, Reg(Rs2(instruction))); break;
                case 3: if (immediate) a.xor(ecx, value); else a.xor(ecx, Reg(Rs2(instruction))); break;
                case 4: if (immediate) a.sub(ecx, value); else a.sub(ecx, Reg(Rs2(instruction))); break;
                case 5: a.and(ecx, edx); break;
                case 6: a.or(ecx, edx); break;
                case 7: a.xor(ecx, edx); break;
                default: throw new InvalidOperationException($"op3 0x{op3:X2} is not an arithmetic instruction the translator knows");
            }
        }
        _flagsLive = false;
        if (rd != 0) a.mov(Reg(rd), ecx);
        if (setsCodes) KeepFlags();
    }

    // SLL, SRL, SRA (B.13): the low five bits of the second operand count, as on x86.
    private void WriteShift(uint instruction, uint op3, int rd)
    {
        X64Assembler a = _a;
        if (rd == 0) return;
        Load(eax, Rs1(instruction));
        _flagsLive = false;
        if (HasImmediate(instruction))
        {
            byte count = (byte)(instruction & 31);
            if (count != 0)
            {
                if (op3 == 0x25) a.shl(eax, count);
                else if (op3 == 0x26) a.shr(eax, count);
                else a.sar(eax, count);
            }
        }
        else
        {
            Load(ecx, Rs2(instruction));
            if (op3 == 0x25) a.shl(eax, cl);
            else if (op3 == 0x26) a.shr(eax, cl);
            else a.sar(eax, cl);
        }
        a.mov(Reg(rd), eax);
    }

    // UMUL, SMUL and the forms that set N and Z from the low word (B.18): Y gets the high word.
    private void WriteMultiply(uint instruction, uint op3, int rd)
    {
        X64Assembler a = _a;
        Load(eax, Rs1(instruction));
        LoadSecond(edx, instruction);
        if ((op3 & 1) != 0)
        {
            a.movsxd(rax, eax);
            a.movsxd(rdx, edx);
        }
        a.imul(rax, rdx);
        _flagsLive = false;
        if (rd != 0) a.mov(Reg(rd), eax);
        a.mov(ecx, eax);
        a.shr(rax, 32);
        a.mov(__dword_ptr[rbx + _layout.Y], eax);
        if ((op3 & 0x10) != 0)
        {
            a.test(ecx, ecx);
            KeepFlags();
        }
    }

    // SAVE and RESTORE (B.20): the sum is made in the old window and written in the new one. A new
    // window that WIM marks is a trap, which the routine takes. There are eight windows.
    private void WriteWindow(uint instruction, bool save, int rd)
    {
        X64Assembler a = _a;
        X64Label exit = ExitHere();
        a.mov(ecx, __dword_ptr[rbx + _layout.CWP]);
        a.add(ecx, save ? -1 : 1);
        a.and(ecx, 7);
        a.mov(edx, __dword_ptr[rbx + _layout.WIM]);
        a.shr(edx, cl);
        a.test(edx, 1);
        a.jnz(exit);
        _flagsLive = false;
        if (rd != 0) LoadAddress(instruction);
        a.mov(__dword_ptr[rbx + _layout.CWP], ecx);
        // The caller's outs are the callee's ins.
        if (save) a.mov(r13, r12);
        else a.mov(r12, r13);
        if (!save)
        {
            a.add(ecx, 1);
            a.and(ecx, 7);
        }
        // A window is 16 registers further on, r8 of window 0 behind the eight globals.
        a.shl(ecx, 6);
        a.lea(save ? r12 : r13, __[rbx + (rcx * 1) + (_layout.RegisterFile + 32)]);
        if (rd != 0) a.mov(Reg(rd), eax);
    }

    // The loads and stores (B.1, B.4) in the lines the data window holds.
    private void WriteMemory(uint instruction, int rd)
    {
        X64Assembler a = _a;
        uint op3 = (instruction >> 19) & 0x3F;
        bool store = (op3 & 4) != 0;
        int size = (op3 & 3) switch { 0 => 4, 1 => 1, 2 => 2, _ => 8 };
        X64Label exit = ExitHere();
        LoadAddress(instruction);
        _flagsLive = false;
        if (size > 1)
        {
            a.test(eax, size - 1);
            a.jnz(exit);
        }
        int keys = store ? _layout.StoreKeys : _layout.LoadKeys;
        int lines = store ? _layout.StoreLines : _layout.LoadLines;
        a.mov(ecx, eax);
        a.shr(ecx, 5);
        a.and(ecx, 127);
        a.mov(edx, eax);
        a.and(edx, -32);
        a.or(edx, __dword_ptr[rbp + (store ? _layout.StoreSpace : _layout.LoadSpace)]);
        a.cmp(edx, __dword_ptr[rbp + (rcx * 4) + keys]);
        a.jne(exit);
        a.mov(ecx, __dword_ptr[rbp + (rcx * 4) + lines]);
        a.and(eax, 31);
        a.shl(ecx, 5);
        // The words are the host's, so byte 0 of a word, its bits 31:24, is the host's byte 3.
        if (size == 1) a.xor(eax, 3);
        else if (size == 2) a.xor(eax, 2);
        a.add(ecx, eax);
        X64Address at = rbp + (rcx * 1) + _layout.DataWords;
        if (store)
        {
            Load(edx, size == 8 ? rd & 0x1E : rd);
            switch (size)
            {
                case 1: a.mov(__byte_ptr[at], dl); break;
                case 2: a.mov(__word_ptr[at], dx); break;
                default: a.mov(__dword_ptr[at], edx); break;
            }
            if (size == 8)
            {
                a.mov(edx, Reg((rd & 0x1E) + 1));
                a.mov(__dword_ptr[at + 4], edx);
            }
            a.add(r9, size == 8 ? 2 : 1);
            return;
        }
        a.add(r8, size == 8 ? 2 : 1);
        if (size == 8)
        {
            // Nothing is written before both words are read; the block holds both.
            a.mov(eax, __dword_ptr[at]);
            a.mov(edx, __dword_ptr[at + 4]);
            if ((rd & 0x1E) != 0) a.mov(Reg(rd & 0x1E), eax);
            a.mov(Reg((rd & 0x1E) + 1), edx);
            return;
        }
        if (rd == 0) return;
        bool signed = (op3 & 8) != 0;
        if (size == 4) a.mov(eax, __dword_ptr[at]);
        else if (size == 2 && signed) a.movsx(rax, __word_ptr[at]);
        else if (size == 2) a.movzx(eax, __word_ptr[at]);
        else if (signed) a.movsx(rax, __byte_ptr[at]);
        else a.movzx(eax, __byte_ptr[at]);
        a.mov(Reg(rd), eax);
    }

    #endregion
}
