//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base;
using RetroCore.NativeCode;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// The generated code of one CPU: its code memory, the blocks made so far, and the way in and out.
/// </summary>
/// <remarks>
/// <para>
/// A block is known by its virtual address, its mode and its eight words. The physical address does
/// not matter: the CPU's fetch window says which words are at a virtual address now, and generated
/// code goes to a block only while the window holds it. Whoever changes a translation, a cache tag or
/// an instruction word closes the window for it, and with that the way to the code; when the window
/// opens again the words are compared once.
/// </para>
/// <para>
/// So a store to an instruction, FLUSH, another process at the same addresses or a new page table
/// need nothing here.
/// </para>
/// </remarks>
internal sealed unsafe class SparcJit : IDisposable
{
    // A block of about 6 translated instructions is some 700 to 1000 bytes of code.
    private const int CodeBytes = 64 * 1024 * 1024;

    // Blocks are looked up by virtual address in sets of four, because the programs of an operating
    // system all start at the same addresses. 65,536 blocks are 2 MB of instructions.
    private const int Ways = 4;
    private const int Sets = 16384;

    // How often the loop meets a block before it is translated. It meets a block at each of its
    // instructions, so this is two or three passes; much of what a system runs, it runs once.
    private const int MeetingsBeforeCode = 16;

    /// <summary>
    /// How often the loop has to meet a block before it is translated; the tests set 1.
    /// </summary>
    public int Meetings = MeetingsBeforeCode;

    // The address space of a user load or store; bit 0 makes it the supervisor's (Version 8 manual,
    // Table I-1 "Suggested ASI Assignments", 0x0A and 0x0B).
    private const uint UserData = 0x0A;
    // The same table: 0x08 user instruction, 0x09 supervisor instruction.
    private const int UserInstructions = 0x08;
    private const uint NoAccess = 0x1E;

    private readonly ExecutableMemory _code;
    private readonly byte[] _contextMemory;
    private readonly SparcJitContext* _context;
    private readonly InstructionWindow _fetch;
    private readonly DataWindow _data;
    private readonly SparcJitLayout _layout;
    private readonly SparcBlockTranslator _translator;
    private RecentInstructions? _recent;
    private SparcJitBlock* _blocks;
    private readonly byte[] _nextWay = new byte[Sets];
    private delegate* unmanaged[SuppressGCTransition]<byte*, SparcJitContext*, void> _enter;
    private long _noCode;
    private long _noSlotCode;

    /// <summary>Blocks translated so far.</summary>
    public long BlocksMade;

    /// <summary>How often generated code was called.</summary>
    public long Calls;

    /// <summary>Instructions generated code ran, annulled delay slots included.</summary>
    public long Instructions;

    /// <summary>How often the code memory was full and every block was dropped.</summary>
    public long Clears;

    /// <summary>How often generated code went back to the loop, by <see cref="SparcJitExit"/>.</summary>
    public readonly long[] Exits = new long[4];

    /// <summary>
    /// For the exits at an instruction the routine has to run, how often by op (bits 31:30) and op3
    /// (bits 24:19), or op2 (bits 24:22) for op 0. Counted only when <see cref="CountsExits"/>.
    /// </summary>
    public readonly long[] ExitInstructions = new long[256];

    /// <summary>Whether <see cref="ExitInstructions"/> is counted.</summary>
    public bool CountsExits;

    private SparcJit(ExecutableMemory code, byte[] contextMemory, SparcJitLayout layout, InstructionWindow fetch, DataWindow data)
    {
        _code = code;
        _contextMemory = contextMemory;
        _context = (SparcJitContext*)Marshal.UnsafeAddrOfPinnedArrayElement(contextMemory, 0);
        _layout = layout;
        _fetch = fetch;
        _data = data;
        _translator = new SparcBlockTranslator(layout);
        _blocks = (SparcJitBlock*)NativeMemory.AlignedAlloc((nuint)((Sets * Ways + 1) * sizeof(SparcJitBlock)), 64);
        WriteSharedCode();
        DropBlocks();
    }

    /// <summary>
    /// Creates the generated code's parts for a CPU.
    /// </summary>
    /// <param name="state">
    /// The CPU state, with its windows set.
    /// </param>
    /// <param name="maker">
    /// What makes the memory for the code, or null for the usual way. A test gives one that refuses.
    /// </param>
    /// <param name="problem">
    /// Receives one line that tells the user why there is none, or null when there is.
    /// </param>
    /// <returns>
    /// The parts, or null when this computer or this machine cannot run generated code: not x86-64
    /// Windows or Linux, the host gives no memory for code, or the CPU has no windows on caches. The
    /// CPU then runs everything with its own routines.
    /// </returns>
    public static SparcJit? TryCreate(ref CpuState state, CodeMemoryMaker? maker, out string? problem)
    {
        const string RunsWithout = " The machine runs without it, only slower.";
        InstructionWindow? fetch = state.FetchWindow;
        DataWindow? data = state.DataWindow;
        if (state.NWindows != 8 || state.Version >= 9)
        {
            problem = "SPARC: generated code needs a Version 7 or 8 processor with eight register windows." + RunsWithout;
            return null;
        }
        if (fetch == null || fetch.Keys.Length != InstructionWindow.BlocksPerPage || data == null || !data.IsPinned)
        {
            problem = "SPARC: generated code needs windows on the caches of the processor, which this machine does not give." + RunsWithout;
            return null;
        }
        byte[] context = GC.AllocateArray<byte>(SparcJitContext.Bytes, pinned: true);
        if (!SparcJitLayout.TryCreate(ref state, context, fetch, data, out SparcJitLayout layout))
        {
            problem = "SPARC: the memory for generated code lies too far from the caches." + RunsWithout;
            return null;
        }
        ExecutableMemory? code = CodeMemory.TryCreate("SPARC", CodeBytes, maker, out problem);
        if (code == null) return null;
        return new SparcJit(code, context, layout, fetch, data);
    }

    /// <summary>
    /// Whether the code notes the instructions it runs.
    /// </summary>
    public bool NotesInstructions => _recent != null;

    /// <summary>
    /// Makes the code note the instructions it runs, or not. All code made so far is dropped and made again when it is
    /// needed: so the code that runs while no client is connected has nothing of the notes in it.
    /// </summary>
    /// <param name="recent">
    /// Where to, or null to note nothing. It must live as long as the code.
    /// </param>
    public void NoteInstructions(RecentInstructions? recent)
    {
        _recent = recent;
        _translator.Notes = recent == null ? null : new X64InstructionNotes(recent.Address, RecentInstructions.NewestOffset, RecentInstructions.NewestMask);
        DropCode();
    }

    /// <summary>
    /// The windows the code was made for; with others it must not run.
    /// </summary>
    /// <param name="state">
    /// The CPU state.
    /// </param>
    /// <returns>
    /// True when the CPU still has them. A watch on memory accesses takes the data window away.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Fits(ref CpuState state) => ReferenceEquals(state.FetchWindow, _fetch) && ReferenceEquals(state.DataWindow, _data);

    /// <summary>
    /// Whether the last <see cref="Run"/> stopped only because the window or the table did not have the next
    /// block, which the next <see cref="Run"/> looks up.
    /// </summary>
    public bool StoppedBetweenBlocks => _context->Reason is (int)SparcJitExit.NotInWindow or (int)SparcJitExit.NoCode;

    /// <summary>
    /// Runs generated code from PC. The caller has checked that nothing is due before the next
    /// instruction and that nPC follows PC.
    /// </summary>
    /// <param name="state">
    /// The CPU state. PC, nPC, the registers and the condition codes are as after the last
    /// instruction run; the caller counts the instructions.
    /// </param>
    /// <param name="budget">
    /// The most instructions to run.
    /// </param>
    /// <param name="owner">
    /// The CPU, for its reports of calls and returns.
    /// </param>
    /// <returns>
    /// The instructions run, 0 when the CPU's own routine has to run the next one.
    /// </returns>
    public int Run(ref CpuState state, int budget, SPARCCpu owner)
    {
        uint supervisor = (state.PSR & CpuState.PSR_S) / CpuState.PSR_S;
        int place = (int)(state.PC >> 5) & (InstructionWindow.BlocksPerPage - 1);
        if (_fetch.Keys[place] != InstructionWindow.Key(state.PC, supervisor)
            && (state.MemoryPath == null || !state.MemoryPath.TryOpenFetchWindow(state.PC, UserInstructions | (int)supervisor)))
        {
            return 0;
        }
        SparcJitBlock* block = (SparcJitBlock*)_fetch.Translations[place];
        long start = block->Entries[(state.PC >> 2) & 7];
        if (start == _noCode)
        {
            if (block->Translated != 0) return 0;
            start = Meet(state.PC, supervisor, place);
            if (start == _noCode) return 0;
        }

        if (budget > SparcJitContext.MostInstructions) budget = SparcJitContext.MostInstructions;
        SparcJitContext* context = _context;
        context->Budget = budget;
        context->Start = start;
        context->Flags = ((uint)state.ICC_N << 15) | ((uint)state.ICC_Z << 14) | ((uint)state.ICC_C << 8) | (uint)state.ICC_V;
        // The keys of the window end in the address space of an access or in 1F, never in 1E, so a
        // closed side answers nothing.
        context->LoadSpace = _data.LoadsOpen ? UserData | supervisor : NoAccess;
        context->StoreSpace = _data.StoresOpen ? UserData | supervisor : NoAccess;
        context->FetchMode = supervisor << 2;
        context->NotRun = 0;
        fixed (uint* file = state.RegFile)
        {
            // Pinning one field keeps the whole object with the state in its place.
            byte* registers = (byte*)file + 32;
            context->OutsAndLocals = (long)(registers + (state.CWP * 64));
            context->Ins = (long)(registers + (((state.CWP + 1) & 7) * 64));
            _enter((byte*)file - _layout.RegisterFile, context);
        }

        int ran = budget - (int)context->Budget;
        if (context->NotRun != 0) _recent!.TakeBack(context->NotRun);
        state.PC = context->PC;
        state.NPC = context->NPC;
        uint flags = context->Flags;
        state.ICC_N = (int)(flags >> 15) & 1;
        state.ICC_Z = (int)(flags >> 14) & 1;
        state.ICC_C = (int)(flags >> 8) & 1;
        state.ICC_V = (int)flags & 1;
        RegisterAccess.SyncPSRFromICC(ref state);
        state.PSR = (state.PSR & ~CpuState.PSR_CWP) | (uint)state.CWP;
        RegisterAccess.UpdateWindowBase(ref state);
        _data.Loads += context->Loads;
        _data.Stores += context->Stores;
        _fetch.Fetches += ran - context->AnnulledSlots;
        if (context->LogBytes != 0) ReportCalls(owner);
        Calls++;
        Instructions += ran;
        Exits[context->Reason]++;
        if (CountsExits && context->Reason == (int)SparcJitExit.Instruction) CountExit(ref state, supervisor);
        return ran;
    }

    // Every call and return, in order, to the debugger's call tracker (SPARCCpu.ReportCall).
    private void ReportCalls(SPARCCpu owner)
    {
        if (owner.CallStack == null) return;
        uint* log = (uint*)((byte*)_context + SparcJitContext.LogOffset);
        int words = (int)(_context->LogBytes >> 2);
        for (int i = 0; i < words; i += 2)
        {
            if ((log[i] & 1) == 0) owner.ReportCall(log[i], log[i + 1]);
            else owner.ReportReturn(log[i] >> 1, log[i + 1]);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CountExit(ref CpuState state, uint supervisor)
    {
        int place = (int)(state.PC >> 5) & (InstructionWindow.BlocksPerPage - 1);
        if (_fetch.Keys[place] != InstructionWindow.Key(state.PC, supervisor)) return;
        uint word = _fetch.Block(place)[(int)(state.PC >> 2) & 7];
        uint op = word >> 30;
        ExitInstructions[(op << 6) | (op == 0 ? (word >> 22) & 7 : (word >> 19) & 0x3F)]++;
    }

    #region Blocks

    // The loop has met a block without code: finds what is known of it, and translates it when it
    // has been met often enough. Gives the address of the code for PC, or of the code that leaves.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private long Meet(uint pc, uint supervisor, int place)
    {
        SparcJitBlock* block = (SparcJitBlock*)_fetch.Translations[place];
        if (block == Nothing)
        {
            block = Find(_fetch.Keys[place], _fetch.Block(place));
            _fetch.Translations[place] = (long)block;
        }
        if (block->Translated == 0)
        {
            if (++block->Met < Meetings) return _noCode;
            if (!Translate(block, pc & ~31u, supervisor, place)) return _noCode;
        }
        return block->Entries[(pc >> 2) & 7];
    }

    // The entry behind the table: a block of which nothing is known.
    private SparcJitBlock* Nothing => _blocks + (Sets * Ways);

    private SparcJitBlock* Find(uint key, ReadOnlySpan<uint> words)
    {
        uint set = ((key >> 5) ^ (key >> 19)) & (Sets - 1);
        SparcJitBlock* first = _blocks + (set * Ways);
        for (int way = 0; way < Ways; way++)
        {
            SparcJitBlock* block = first + way;
            if (block->Key == key && words.SequenceEqual(new ReadOnlySpan<uint>(block->Words, SparcBlockTranslator.WordsPerBlock))) return block;
        }

        SparcJitBlock* taken = first + _nextWay[set];
        _nextWay[set] = (byte)((_nextWay[set] + 1) & (Ways - 1));
        // The window may still name the block that gives up its place.
        long[] translations = _fetch.Translations;
        for (int i = 0; i < translations.Length; i++)
        {
            if (translations[i] == (long)taken) translations[i] = (long)Nothing;
        }
        SetEmpty(taken);
        taken->Key = key;
        words.CopyTo(new Span<uint>(taken->Words, SparcBlockTranslator.WordsPerBlock));
        return taken;
    }

    private bool Translate(SparcJitBlock* block, uint address, uint supervisor, int place)
    {
        Span<int> offsets = stackalloc int[SparcBlockTranslator.WordsPerBlock + 1];
        byte[] bytes = _translator.Translate(address, supervisor, _fetch.Block(place), offsets);
        block->Translated = 1;
        if (bytes.Length == 0) return true;
        nint start = _code.Write(bytes);
        if (start == 0)
        {
            // Full: everything goes, this block too, and what is still run is made again.
            Clears++;
            DropCode();
            return false;
        }
        for (int i = 0; i < offsets.Length; i++)
        {
            if (offsets[i] >= 0) block->Entries[i] = start + offsets[i];
        }
        BlocksMade++;
        return true;
    }

    private void DropCode()
    {
        _code.Clear();
        WriteSharedCode();
        DropBlocks();
    }

    private void DropBlocks()
    {
        for (int i = 0; i <= Sets * Ways; i++)
        {
            SetEmpty(_blocks + i);
        }
        Array.Clear(_nextWay);
        _fetch.NoTranslation = (long)Nothing;
    }

    private void SetEmpty(SparcJitBlock* block)
    {
        for (int i = 0; i < SparcBlockTranslator.WordsPerBlock; i++)
        {
            block->Entries[i] = _noCode;
        }
        block->Entries[SparcJitBlock.SlotEntry] = _noSlotCode;
        block->Key = ~0u;                                     // no instruction address gives this key
        block->Met = 0;
        block->Translated = 0;
    }

    #endregion

    #region The way in and out

    // The code every block shares: the entry the loop calls, the exits, and the way to a block whose
    // address is known only when the code runs.
    private void WriteSharedCode()
    {
        X64Assembler a = new X64Assembler();
        X64Label exitAt = a.CreateLabel();
        X64Label exitNext = a.CreateLabel();
        X64Label notInWindow = a.CreateLabel();
        X64Label slotNotInWindow = a.CreateLabel();
        X64Label noCode = a.CreateLabel();
        X64Label noSlotCode = a.CreateLabel();
        X64Label transfer = a.CreateLabel();

        // In: the registers a called routine must keep on Windows or on Linux are kept.
        X64Reg64[] kept = { rbx, rbp, rsi, rdi, r12, r13, r14, r15 };
        for (int i = 0; i < kept.Length; i++) a.push(kept[i]);
        a.mov(rbx, X64Code.FirstArgument);
        a.mov(rbp, X64Code.SecondArgument);
        a.mov(r15, Field(nameof(SparcJitContext.Budget)));
        a.mov(r14d, Field32(nameof(SparcJitContext.Flags)));
        a.mov(r12, Field(nameof(SparcJitContext.OutsAndLocals)));
        a.mov(r13, Field(nameof(SparcJitContext.Ins)));
        a.xor(r8d, r8d);
        a.xor(r9d, r9d);
        a.xor(r10d, r10d);
        a.xor(r11d, r11d);
        a.jmp(Field(nameof(SparcJitContext.Start)));

        // To the block at edi. The shift leaves bits 11:5 times 4 for the keys, times 8 for the blocks.
        a.Label(ref transfer);
        a.mov(ecx, edi);
        a.shr(ecx, 5);
        a.and(ecx, InstructionWindow.BlocksPerPage - 1);
        a.mov(eax, edi);
        a.and(eax, ~0x1C);
        a.or(eax, Field32(nameof(SparcJitContext.FetchMode)));
        a.cmp(eax, __dword_ptr[rbp + (rcx * 4) + _layout.FetchKeys]);
        a.jne(notInWindow);
        a.mov(rax, __qword_ptr[rbp + (rcx * 8) + _layout.FetchTranslations]);
        a.mov(ecx, edi);
        a.and(ecx, 0x1C);
        a.jmp(__qword_ptr[rax + (rcx * 2)]);

        // Out, with PC in edi and nPC behind it.
        a.Label(ref notInWindow);
        a.mov(eax, (int)SparcJitExit.NotInWindow);
        a.jmp(exitNext);
        a.Label(ref noCode);
        a.mov(eax, (int)SparcJitExit.NoCode);
        a.Label(ref exitNext);
        a.lea(rsi, __[rdi + 4]);
        a.jmp(exitAt);

        // Out before a delay slot: PC in esi, nPC in edi.
        a.Label(ref slotNotInWindow);
        a.mov(eax, (int)SparcJitExit.NotInWindow);
        X64Label swap = a.CreateLabel();
        a.jmp(swap);
        a.Label(ref noSlotCode);
        a.mov(eax, (int)SparcJitExit.NoCode);
        a.Label(ref swap);
        a.mov(ecx, esi);
        a.mov(esi, edi);
        a.mov(edi, ecx);

        // Out, with PC in edi, nPC in esi and the reason in eax.
        a.Label(ref exitAt);
        a.mov(Field32(nameof(SparcJitContext.PC)), edi);
        a.mov(Field32(nameof(SparcJitContext.NPC)), esi);
        a.mov(Field32(nameof(SparcJitContext.Reason)), eax);
        a.mov(Field32(nameof(SparcJitContext.Flags)), r14d);
        a.mov(Field(nameof(SparcJitContext.Budget)), r15);
        a.mov(Field(nameof(SparcJitContext.Loads)), r8);
        a.mov(Field(nameof(SparcJitContext.Stores)), r9);
        a.mov(Field(nameof(SparcJitContext.LogBytes)), r10);
        a.mov(Field(nameof(SparcJitContext.AnnulledSlots)), r11);
        for (int i = kept.Length - 1; i >= 0; i--) a.pop(kept[i]);
        a.ret();

        byte[] bytes = a.Assemble();
        nint start = _code.Write(bytes);
        if (start == 0) throw new InvalidOperationException($"the code memory has no room for the {bytes.Length} bytes every block shares");
        _enter = (delegate* unmanaged[SuppressGCTransition]<byte*, SparcJitContext*, void>)start;
        _context->ExitAt = start + a.OffsetOf(exitAt);
        _context->ExitNext = start + a.OffsetOf(exitNext);
        _context->ExitNotInWindow = start + a.OffsetOf(notInWindow);
        _context->ExitSlotNotInWindow = start + a.OffsetOf(slotNotInWindow);
        _context->Transfer = start + a.OffsetOf(transfer);
        _noCode = start + a.OffsetOf(noCode);
        _noSlotCode = start + a.OffsetOf(noSlotCode);
    }

    private static X64Memory Field(string name) => __qword_ptr[rbp + SparcJitLayout.Of(name)];

    private static X64Memory Field32(string name) => __dword_ptr[rbp + SparcJitLayout.Of(name)];

    #endregion

    /// <summary>
    /// Gives the code memory and the block table back. The fetch window forgets the blocks first.
    /// </summary>
    public void Dispose()
    {
        if (_blocks == null) return;
        _fetch.NoTranslation = 0;
        _code.Dispose();
        NativeMemory.AlignedFree(_blocks);
        _blocks = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Frees the block table of a CPU nobody disposed of; the code memory frees itself.
    /// </summary>
    ~SparcJit()
    {
        if (_blocks == null) return;
        NativeMemory.AlignedFree(_blocks);
        _blocks = null;
    }
}
