//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.NativeCode;

namespace RetroCore.CPU.RiscV
{
    public partial class CpuRiscV
    {
        // The JIT's blocks and their code, made when the JIT is first switched on.
        private JitBlockCache? _jitBlocks;
        private ExecutableMemory? _jitCode;
        private JitMemoryTables? _jitMemory;
        // The assembler every block is written with, emptied for each: a new one per block grew
        // its instruction list from nothing every time, and those copies cost about 70 ms of the
        // 520 ms spent making blocks on the first 2 billion desktop-boot instructions (measured
        // 2026-11-01).
        private X64Assembler? _jitAssembler;
        // The block TranslateJitBlock made last, for MakeJitBlock to fill its patch sites in;
        // null when it returned the "leave at once" code, which has none.
        private X64Block? _jitMade;
        // The patch site generated code last left through (CpuStateRiscV.JitExitSite), with the PC
        // it left with, the mode word it ran under and how many code clears there had been: a
        // later lookup that finds code at that PC under that mode, with no clear since, writes the
        // direct jump (PatchJitExit).
        private ulong _jitSitePc;
        private ulong _jitSiteContext;
        private long _jitSiteClears;
        private bool _jitOn;
        // Writes the notes for the debugger's list of the last instructions into the blocks (CpuBase.Recent), or null while
        // no client is connected: the blocks then have nothing of it. Changed by the thread that runs the hart only.
        private X64InstructionNotes? _jitNotes;
        // One line that tells why the JIT is off although it is wanted, or null.
        private string? _whyNoJit;
        private readonly object _jitStopLock = new object();
        // The bits of JitStop.
        private const int JitStopped = 1;       // the debugger or an error has stopped the CPU
        private const int JitWatched = 2;       // somebody watches each instruction, the data or the bus
        private const int JitOtherCode = 4;     // a debugger client has come or gone: _jitNotes is not as it has to be
        // JitReturns, JitMemoryExits.
        private readonly long[] _jitReturns = new long[6];
        private readonly long[] _jitMemoryExits = new long[3];
        private uint _jitThreshold = 1000;
        // JitUntranslated, by major opcode.
        private readonly long[] _jitUntranslated = new long[128];
        // JitUntranslatedSystem, by funct3 and bits 31:20.
        private readonly long[] _jitUntranslatedSystem = new long[8 * 4096];

        // One slot per block start, picked by the PC, so two hot starts 512 KiB apart share a slot
        // and push each other out, and each must be entered JitThreshold times again before it
        // gets code back. Measured 2026-11-01 on the first 2 billion instructions of the Debian
        // desktop boot, three runs each: 16,384 slots 132-138 million instructions per second
        // (9,500 blocks made), 65,536 slots 247-257 (5,800), 262,144 slots 242-252 (5,800). The
        // longer run shows what the first 2 billion do not: on the first 8 billion, with the
        // address space out of the key and 64 MiB of code, 65,536 slots made 49,000 blocks at 242.5
        // million a second (4.5 million starts over for another PC), 262,144 slots 38,200 blocks at
        // 263.2 (1.5 million), 1,048,576 slots 29,400 at 279.1 (0.7 million) for 64 MiB of table.
        // An entry is 64 bytes, so 262,144 slots are 16 MiB.
        private const int JitSlots = 65536;

        // Blocks one set holds. With one, Linux processes push each other's code out: each has its
        // own code at the same virtual addresses, and the address space is not in the key. Measured
        // 2026-11-01 over 40 billion desktop-boot instructions with 262,144 one-block slots: up to
        // 27,000 blocks with code pushed out per billion instructions from 8 billion on, 20,000 to
        // 30,000 blocks made per billion, and 37 to 160 million instructions a second, under the
        // 62 to 81 with the JIT off. 65,536 sets of 4 keep the same 16 MiB.
        private const int JitWays = 4;

        // When the code pages are full every block is dropped and made again once hot. Measured
        // 2026-11-01 on the first 8 billion desktop-boot instructions with 262,144 slots: 16 MiB
        // filled 7 times (258.3 million a second), 64 MiB once (263.2), 128 MiB once (268.1). A
        // block is about 3 KiB of code (73 bytes per guest instruction). Over 40 billion
        // desktop-boot instructions (measured 2026-11-01, 4-way sets) 64 MiB still filled about
        // once per billion from 7 billion on, each time dropping every block to be made again.
        // The pages are committed when the section is made but only touched as code is written.
        private const int JitCodeBytes = 256 * 1024 * 1024;

        // The store for the guest byte copies the blocks were made from; full, it drops every
        // block like full code pages. A guest instruction is 2 or 4 bytes against about 73 bytes
        // of code, so 1/16 of JitCodeBytes fills after the code pages do.
        private const int JitGuestBytes = 16 * 1024 * 1024;

        // The mstatus bits that change how the same PC translates or what its code may do:
        // SUM and MXR (what S-mode loads may reach), MPRV and MPP (whose translation M-mode loads
        // use), FS (whether F and D instructions are allowed). The privilege goes in bits 1:0,
        // which none of these use.
        private const uint JitContextBits = CSRFile.MSTATUS_SUM | CSRFile.MSTATUS_MXR | CSRFile.MSTATUS_MPRV | CSRFile.MSTATUS_MPP | CSRFile.MSTATUS_FS;

        /// <summary>
        /// What the JIT does now.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <see cref="CpuJit.Automatic"/> means off. A block is translated from the RV64I and M instructions, their C forms,
        /// the branches and jumps, and the integer loads and stores, through direct branches inside
        /// its 4 KiB page. Loads and stores go straight to the RAM array through the inline page
        /// tables (<see cref="JitMemoryTables"/>), a misaligned one too when it lies inside one
        /// page; a page not in them, or an access that runs into the next page, leaves the block
        /// before that instruction. A block ends before
        /// any other instruction, which <see cref="RunAhead"/> then runs as with the JIT off.
        /// Guest registers stay in the state struct. An RV32 hart gets the same translation with
        /// 32-bit results, addresses and PCs, as its own instruction handlers make them, Zbb
        /// included, with RV32's encodings.
        /// </para>
        /// <para>
        /// A block runs at most the step budget it is given and counts what it ran exactly, so
        /// every counter and device deadline lands after the same instruction as with the JIT off.
        /// Each block keeps a copy of the guest bytes it was made from and is made again when they
        /// change.
        /// </para>
        /// <para>
        /// A block is entered only where a decoded run may be used (the same fetch, PMP and RAM
        /// checks), after the breakpoint check and after any interrupt is taken, and never while somebody
        /// watches: a breakpoint, a register watch, a trace, a data breakpoint, or a listener on the bus. When one of
        /// them comes while a block runs, the block is left at its end or at the next turn of a loop in it.
        /// </para>
        /// <para>
        /// A debugger client that only looks on does not stop generated code: the blocks then note their instructions
        /// for the list of the last ones. When a client comes or goes, all blocks are dropped and made again once hot.
        /// </para>
        /// </remarks>
        protected override CpuJitState JitState
        {
            get
            {
                if (!_jitOn) return CpuJitState.Off;
                return (Volatile.Read(ref _regs.State.JitStop) & JitWatched) != 0 ? CpuJitState.Waiting : CpuJitState.On;
            }
        }

        /// <inheritdoc/>
        protected override string WhyNoJit => _whyNoJit ?? base.WhyNoJit;

        /// <inheritdoc/>
        protected override void OnOptionsChanged() => SwitchJit();

        // Makes the JIT as Options say. Where there is no memory for the code, _whyNoJit keeps the reason.
        private void SwitchJit()
        {
            bool on = IsJitWanted;
            _whyNoJit = null;
            if (on && !_jitOn)
            {
                ExecutableMemory? code = RetroCore.NativeCode.CodeMemory.TryCreate("RISC-V", JitCodeBytes, CodeMemory, out _whyNoJit);
                if (code == null) return;
                _jitBlocks = new JitBlockCache(JitSlots, JitGuestBytes, JitWays) { Threshold = _jitThreshold };
                _jitCode = code;
                _jitMemory = new JitMemoryTables();
                _jitAssembler = new X64Assembler();
                ref CpuStateRiscV s = ref _regs.State;
                s.JitMemory = _jitMemory;
                s.Csrs.Tlb.Jit = _jitMemory;
                _jitNotes = NewJitNotes();
            }
            else if (!on && _jitOn)
            {
                // The code names the tables' addresses, so both go together.
                ref CpuStateRiscV s = ref _regs.State;
                s.JitMemory = null;
                s.Csrs.Tlb.Jit = null;
                _jitMemory?.Dispose();
                _jitMemory = null;
                _jitCode?.Dispose();
                _jitCode = null;
                _jitBlocks = null;
                _jitAssembler = null;
                _jitNotes = null;
            }
            _jitOn = on;
            UpdateJitStop();
        }

        private X64InstructionNotes? NewJitNotes()
            => WantsRecentAddresses ? new X64InstructionNotes(Recent.Address, RecentInstructions.NewestOffset, RecentInstructions.NewestMask) : null;

        // Called by the thread that runs the hart, between two calls of generated code, while JitWatched or JitOtherCode is
        // set. False when generated code must not run. When a client has come or gone every block is dropped, so that the
        // code that runs without a client has nothing of the notes in it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool JitMayRun(ref CpuStateRiscV s)
        {
            int stop = Volatile.Read(ref s.JitStop);
            if ((stop & JitWatched) != 0) return false;
            if ((stop & JitOtherCode) == 0) return true;
            _jitNotes = NewJitNotes();
            _jitCode!.Clear();
            _jitBlocks!.Clear();
            // The exit it names is gone with the code.
            s.JitExitSite = 0;
            UpdateJitStop();
            return true;
        }

        /// <summary>
        /// What makes the memory for generated code; null for the usual way. A test puts one here that refuses.
        /// </summary>
        internal CodeMemoryMaker? CodeMemory;

        /// <inheritdoc/>
        protected override void WatchersChanged() => UpdateJitStop();

        // Works out JitStop. Called after each change of what it depends on, by the thread that made the change.
        // The lock keeps two callers from leaving the older answer behind.
        private void UpdateJitStop()
        {
            // The base class calls this from its constructor, when there are no registers yet.
            if (_regs == null) return;
            lock (_jitStopLock)
            {
                int stop = StopMode != StopMode.NONE ? JitStopped : 0;
                if (IsObservedAtEachInstruction || _dataWatch != null || (_directRam != null && _directRam.Data == null)) stop |= JitWatched;
                if (_jitOn && WantsRecentAddresses != (_jitNotes != null)) stop |= JitOtherCode;
                Volatile.Write(ref _regs.State.JitStop, (byte)stop);
            }
        }

        /// <summary>
        /// How often a start PC must be entered before its block is made; at least 1, 1000 by
        /// default.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Set to 0.
        /// </exception>
        public uint JitThreshold
        {
            get => _jitThreshold;
            set
            {
                if (value == 0) throw new ArgumentOutOfRangeException(nameof(value), value, "a block needs at least one entry before it is made");
                _jitThreshold = value;
                if (_jitBlocks != null) _jitBlocks.Threshold = value;
            }
        }

        /// <summary>
        /// How many blocks were made since the hart was created, over every time the JIT was on.
        /// </summary>
        public long JitBlocksMade { get; private set; }

        /// <summary>
        /// How many times generated code was called since the hart was created.
        /// </summary>
        public long JitBlockCalls { get; private set; }

        /// <summary>
        /// How many guest instructions generated code ran since the hart was created.
        /// </summary>
        public long JitSteps { get; private set; }

        /// <summary>
        /// How many times the code pages or the guest byte store were full and every block was
        /// dropped, since the hart was created.
        /// </summary>
        public long JitCodeClears { get; private set; }

        /// <summary>
        /// How many exits of generated code were turned into a direct jump to the block they go
        /// to, since the hart was created.
        /// </summary>
        public long JitExitsPatched { get; private set; }

        /// <summary>
        /// How many blocks with code were pushed out of a full set of the block cache to make room
        /// for another start, since the JIT was last switched on.
        /// </summary>
        public long JitSlotTakeovers => _jitBlocks?.Evictions ?? 0;

        /// <summary>
        /// How many times a block with code for the PC and mode was passed over because its guest
        /// bytes were not the ones at the PC now (changed code, or another address space's code at
        /// the same virtual address), since the JIT was last switched on.
        /// </summary>
        public long JitBytesChanged => _jitBlocks?.Mismatches ?? 0;

        /// <summary>
        /// How many times a block was looked for, whether or not it then had code, since the hart
        /// was created.
        /// </summary>
        public long JitLookups { get; private set; }

        /// <summary>
        /// How many times generated code went on from one block into another in the same call
        /// instead of returning (a branch, JAL or the end of a block, to a block in the same page).
        /// </summary>
        public long JitChains => _regs.State.JitChains;

        /// <summary>
        /// How many guest bytes the blocks made since the hart was created were made from: each
        /// block's chain entry compares that many bytes every time another block goes on into it.
        /// </summary>
        public long JitGuestBytesMade { get; private set; }

        /// <summary>
        /// How long translating the blocks made since the hart was created took, in
        /// <see cref="System.Diagnostics.Stopwatch"/> ticks (the walk, the code written by the
        /// assembler and its bytes; not copying them into the code pages).
        /// </summary>
        public long JitMakeTicks { get; private set; }

        /// <summary>
        /// How many bytes of host code the blocks made since the hart was created came to.
        /// </summary>
        public long JitCodeBytesMade { get; private set; }

        /// <summary>
        /// How many guest instructions the blocks made since the hart was created translate.
        /// </summary>
        public long JitInstructionsMade { get; private set; }

        /// <summary>
        /// The part of <see cref="JitMakeTicks"/> spent encoding the blocks' host instructions and
        /// laying them out (the exits and chain entry written at the end, then the bytes).
        /// </summary>
        public long JitLayoutTicks { get; private set; }

        /// <summary>
        /// How many host instructions the blocks made since the hart was created were written as,
        /// before encoding.
        /// </summary>
        public long JitHostInstructionsMade { get; private set; }

        /// <summary>
        /// How many times generated code returned to the hart's loop between blocks with budget
        /// left, since the hart was created: by kind (0: at a load, store or atomic; 1: at a PC in
        /// the page the block that returned started in; 2: in another page), and by whether the
        /// block at the new PC had code (index kind * 2 + 1) or not (kind * 2).
        /// </summary>
        /// <param name="index">kind * 2, plus 1 when the block at the new PC had code.</param>
        /// <returns>The count.</returns>
        public long JitReturns(int index) => _jitReturns[index % 6];

        /// <summary>
        /// The returns <see cref="JitReturns"/> counts at a load, store or atomic, by what the
        /// table generated code looked the access's page up in held for it: 0, the page (the access
        /// crosses into the next page); 1, another page in its slot; 2, nothing in its slot.
        /// </summary>
        /// <param name="kind">0, 1 or 2.</param>
        /// <returns>The count.</returns>
        public long JitMemoryExits(int kind) => _jitMemoryExits[kind % 3];

        /// <summary>
        /// The JIT's block cache entries, every way of every set, for measurements; empty while
        /// the JIT is off. An entry with <see cref="JitBlock.Code"/> 0 has no code yet.
        /// </summary>
        public ReadOnlySpan<JitBlock> JitBlockEntries => _jitBlocks == null ? ReadOnlySpan<JitBlock>.Empty : _jitBlocks.Blocks;

        /// <summary>
        /// Where the generated code lies, for measurements: the first byte of the code pages and
        /// the bytes written so far; both 0 while the JIT is off.
        /// </summary>
        public (nint Start, int Used) JitCodePages => _jitCode == null ? (0, 0) : (_jitCode.Start, _jitCode.Used);

        /// <summary>
        /// How many lookups found a block that has not been entered often enough yet to get code
        /// (<see cref="JitThreshold"/>), since the hart was created.
        /// </summary>
        public long JitLookupsNotHot { get; private set; }

        /// <summary>
        /// How many lookups found a block whose code translates nothing, because its first
        /// instruction is one the translator leaves to the hart, by that instruction's major
        /// opcode (bits 6:0 of its 32-bit form; a C instruction counts as the one it expands to),
        /// since the hart was created.
        /// </summary>
        /// <param name="majorOpcode">0 to 127.</param>
        /// <returns>The count.</returns>
        public long JitUntranslated(int majorOpcode) => _jitUntranslated[majorOpcode & 0x7F];

        /// <summary>
        /// Like <see cref="JitUntranslated"/> for the SYSTEM opcode only, by funct3 (bits 14:12)
        /// and the CSR number or funct12 (bits 31:20): index funct3 * 4096 + bits 31:20.
        /// </summary>
        /// <param name="index">funct3 * 4096 + bits 31:20.</param>
        /// <returns>The count.</returns>
        public long JitUntranslatedSystem(int index) => _jitUntranslatedSystem[index & 0x7FFF];

        /// <summary>
        /// How many blocks without code lost their entry count to another start in their set, and
        /// the entries they had counted, since the JIT was last switched on.
        /// </summary>
        public (long Blocks, long Entries) JitCountsLost => _jitBlocks == null ? (0, 0) : (_jitBlocks.CountsLost, _jitBlocks.EntriesLost);

        // Called by RunAhead, when the JIT is on, before the decoded run is looked up, with the
        // code at PC in ram at offset (CodeAddress found it, so fetching there is allowed). Finds
        // or starts the block for PC under the hart's mode; a block whose guest bytes are not the
        // bytes at PC now is started over. Makes the code once the start is hot. True when the
        // block now has code that translates at least one instruction, for RunJitBlock to call.
        // Changes nothing the guest can see. Out of line, so RunAhead stays small when the JIT
        // is off.
        //
        // The address space (satp) is not part of the key, so every address space shares the
        // block for a virtual PC (the plan's lookup: "a satp write never drops a block"). Nothing
        // in a block depends on satp: its code depends on the virtual PC, its guest bytes and the
        // mode word; the bytes are compared with the RAM the PC translates to now, here and in
        // every chain entry (at the page's host address the hart's own fetch translation found);
        // the fetch, PMP and RAM checks are RunAhead's, on every entry; and loads and stores
        // look their page up at run time in tables emptied when satp changes (JitMemoryTables).
        // Two address spaces with different code at one virtual PC get a block each in the PC's
        // set, told apart by their bytes (JitBlockCache.Lookup), as long as the set has room
        // (JitWays). Measured 2026-11-01 on the first 8 billion
        // instructions of the Debian desktop boot with satp in the key: 5.3 million starts over
        // for another address space, 14,934 of them dropping a block's code (of 46,000 made),
        // because Linux gives each process its own satp and its kernel code is the same in all.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool FindJitBlock(ref CpuStateRiscV s, byte[] ram, int offset)
        {
            JitBlockCache cache = _jitBlocks!;
            JitLookups++;
            ulong pc = s.PC;
            ulong context = (s.Csrs.Mstatus & JitContextBits) | s.PrivMode;
            const ulong space = 0;
            // The block is now the first entry of its set, where RunJitBlock and chaining code find it.
            ref JitBlock block = ref cache.Lookup(pc, context, space, ram.AsSpan(offset));
            if (block.Code == 0)
            {
                if (!cache.Enter(ref block))
                {
                    JitLookupsNotHot++;
                    return false;
                }
                MakeJitBlock(cache, ref block, ram, offset);
                JitBlocksMade++;
            }
            if (block.Instructions != 0) return true;
            CountUntranslated(ram, offset);
            return false;
        }

        // Counts one return from generated code to ChainJitBlocks, for JitReturns: the block that
        // ran started at `from`, the hart is now at `to` (offset in ram), and found says whether the
        // block there has code to call. Kind 0: the instruction at `to` is a load, store or atomic
        // (the block left before it, its page not in the load or store table); 1: `to` is in the
        // page `from` is in; 2: another page.
        private void CountJitReturn(ref CpuStateRiscV s, ulong from, ulong to, bool found, byte[] ram, int offset)
        {
            uint ir = (uint)(ram[offset] | ram[offset + 1] << 8);
            uint word = _hasC && (ir & 0x3u) != 0x3u ? _expand16[ir] : offset + 4 <= ram.Length ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan(offset)) : ir;
            uint major = word & 0x7Fu;
            int kind = major == 0x03u || major == 0x23u || major == 0x2Fu ? 0 : ((from ^ to) >> 12) == 0 ? 1 : 2;
            _jitReturns[kind * 2 + (found ? 1 : 0)]++;
            if (kind != 0) return;

            // The access's page in the table generated code looked in: there (the exit had another
            // cause: the access crosses into the next page), another page in its slot, or none.
            long imm = major == 0x23u ? (long)(int)(((word >> 25) << 5) | ((word >> 7) & 0x1Fu)) << 52 >> 52
                     : major == 0x03u ? (long)(int)word >> 20 : 0;
            ulong vaddr = Unsafe.Add(ref s.X0, (int)((word >> 15) & 31u)) + (ulong)imm;
            ulong context = (s.Csrs.Mstatus & JitContextBits) | s.PrivMode;
            JitPageTable table = major == 0x03u ? _jitMemory!.LoadsFor(context) : _jitMemory!.StoresFor(context);
            ulong vpn = vaddr >> 12;
            int memoryKind = table.TryFind(vpn, out _) ? 0 : SlotTag(table, vpn) != 0 ? 1 : 2;
            _jitMemoryExits[memoryKind]++;
        }

        // The tag in the slot page vpn would use: 0 for an empty slot.
        private static unsafe ulong SlotTag(JitPageTable table, ulong vpn)
            => *(ulong*)(table.Address + (nint)((vpn & table.SlotMask) * JitPageTable.EntryBytes + JitPageTable.TagOffset));

        // Counts the instruction a block that translates nothing starts at, by its 32-bit form's
        // major opcode (bits 6:0), for JitUntranslated.
        private void CountUntranslated(byte[] ram, int offset)
        {
            if (offset + 2 > ram.Length) return;
            uint ir = (uint)(ram[offset] | ram[offset + 1] << 8);
            uint word = _hasC && (ir & 0x3u) != 0x3u ? _expand16[ir] : offset + 4 <= ram.Length ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan(offset)) : ir;
            _jitUntranslated[word & 0x7Fu]++;
            if ((word & 0x7Fu) == 0x73u) _jitUntranslatedSystem[(int)(((word >> 12) & 7u) * 4096u + (word >> 20))]++;
        }

        // Calls the code FindJitBlock just found for PC, after RunAhead's breakpoint and
        // interrupt checks (neither changed PC, the mode or the address space, or RunAhead
        // has returned), and counts what it ran exactly as the decoded run counts each
        // instruction it runs: minstret, mcycle and the two instruction and cycle totals. ram is
        // the array the code was found in, ramStart its first address, offset where PC's code is in it. Returns the
        // instructions run, 0 when none (the caller then runs the decoded run).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private unsafe int RunJitBlock(ref CpuStateRiscV s, int maxSteps, byte[] ram, uint ramStart, int offset)
        {
            ulong pc = s.PC;
            ref JitBlock block = ref _jitBlocks!.Slot(pc);

            // The code's first segment charges all its instructions to the budget before it runs
            // any, so with less budget left it would return 0 having done nothing; the call is
            // skipped. Measured 2026-11-01 on the first 2 billion desktop-boot instructions: 3.7
            // million of the 84 million calls were these.
            if (maxSteps < block.FirstSegment) return 0;

            // The page tables must match the hart as it is now (an entry made under another
            // privilege or address space would send an access to the wrong place), and the RAM
            // array the RAM offsets in them are counted from is pinned for the call. ram is the
            // window's array InJitRam found, the one the tables are kept for.
            JitMemoryTables tables = _jitMemory!;
            tables.Current(ref s, ram, ramStart);
            // The page PC is in, for the chain entries of the blocks this one may jump into in this
            // page: its host address when the whole page is in the array, else 0, which makes every
            // chain entry leave. The checks made before this call answer for the whole page, so it
            // goes in the fetch table, for blocks in other pages to go on into this one.
            int page = offset - (int)(pc & 0xFFFul);
            bool whole = page >= 0 && page <= ram.Length - 0x1000;
            tables.NoteFetch(ref s, pc, whole ? page : -1);
            long ran;
            fixed (byte* state = &Unsafe.As<CpuStateRiscV, byte>(ref s))
            fixed (byte* ramBase = ram)
            {
                s.JitRamBase = (nint)ramBase;
                s.JitRamStart = ramStart;
                s.JitPage = whole ? (nint)(ramBase + page) : 0;
                s.JitStatus = s.Csrs.MstatusAddress;
                s.JitExitSite = 0;
                s.JitNotRun = 0;
                ran = ((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)block.Code)(state, maxSteps);
                s.JitRamBase = 0;
                s.JitPage = 0;
            }
            if (s.JitNotRun != 0) Recent.TakeBack(s.JitNotRun);
            JitBlockCalls++;
            // A patch site the code left through is kept for the next lookup, unless an sstatus
            // write changed the mode word (JitRecheck): then the mode now is not the one the
            // block ran under.
            if (s.JitExitSite != 0)
            {
                if (s.JitRecheck != 0)
                {
                    s.JitExitSite = 0;
                }
                else
                {
                    _jitSitePc = s.PC;
                    _jitSiteContext = (s.Csrs.Mstatus & JitContextBits) | s.PrivMode;
                    _jitSiteClears = JitCodeClears;
                }
            }
            if (ran == 0) return 0;
            if (ran < 0 || ran > maxSteps) throw new InvalidOperationException($"a generated block at 0x{pc:X} reported {ran} instructions for a budget of {maxSteps}");
            // The only CSR generated code changes is sstatus, which holds no counter control, so
            // the counter steps are the same for every instruction it ran.
            CSRFile csrs = s.Csrs;
            csrs.Minstret += (ulong)ran * csrs.InstretStep;
            csrs.Mcycle += (ulong)ran * csrs.CycleStep;
            s.TotalInstructionsExecuted += ran;
            TotalInstructionsExecuted += ran;
            TotalCycles += ran;
            JitSteps += ran;
            return (int)ran;
        }

        // Translates the block and writes its code and its guest byte copy. When the code pages or
        // the byte store are full, every block is dropped (the cache with them, since its entries
        // point into the pages) and this one is written first.
        private void MakeJitBlock(JitBlockCache cache, ref JitBlock block, byte[] ram, int offset)
        {
            ExecutableMemory code = _jitCode!;
            ulong pc = block.Pc;
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            byte[] bytes = TranslateJitBlock(pc, block.Context, block.AddressSpace, ram, offset, out int guestBytes, out int instructions, out int firstSegment, out int chainEntry);
            JitMakeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
            JitCodeBytesMade += bytes.Length;
            JitInstructionsMade += instructions;
            ReadOnlySpan<byte> guest = ram.AsSpan(offset, guestBytes);
            X64Block? made = _jitMade;
            nint at = WriteJitCode(code, made, bytes);
            if (at == 0 || !cache.Keep(ref block, guest))
            {
                ulong context = block.Context;
                ulong space = block.AddressSpace;
                code.Clear();
                cache.Clear();
                JitCodeClears++;
                JitBlockCache.Start(ref block, pc, context, space);
                at = WriteJitCode(code, made, bytes);
                if (at == 0) throw new InvalidOperationException($"a block of {bytes.Length} bytes does not fit in empty code pages of {code.Capacity}");
                if (!cache.Keep(ref block, guest)) throw new InvalidOperationException($"a block made from {guestBytes} guest bytes does not fit in an empty byte store");
            }
            JitGuestBytesMade += guestBytes;
            block.Code = at;
            block.ChainEntry = chainEntry >= 0 ? at + chainEntry : 0;
            block.Instructions = instructions;
            block.FirstSegment = firstSegment;
        }

        // Writes a block's code into the pages with its patch sites' offsets filled in for the
        // address it lands at (made is null for code with none); 0 when the pages have no room.
        private static nint WriteJitCode(ExecutableMemory code, X64Block? made, byte[] bytes)
        {
            nint next = code.NextAddress(bytes.Length);
            if (next == 0) return 0;
            made?.FillSites(bytes, next, code.Start);
            nint at = code.Write(bytes);
            if (at != next) throw new InvalidOperationException($"a block of {bytes.Length} bytes was written at 0x{at:X}, not at 0x{next:X} where its patch sites were filled in for");
            return at;
        }

        // Called when FindJitBlock has just found code that runs something for PC, while a patch
        // site generated code left through is kept (s.JitExitSite): when PC is the one the code
        // left with, the mode word is the one it ran under (an interrupt, a trap or anything else
        // run in between may have changed either) and the code pages were not emptied since (the
        // site would be in another block's code now), writes a direct jump to the found block's
        // chain entry over the site, so the next run goes straight on. The found block is the
        // first entry of its set, made under this mode. The site is dropped either way. The jump
        // never has to be undone (X64Block.UseExitSites).
        private void PatchJitExit(ref CpuStateRiscV s)
        {
            int site = s.JitExitSite;
            s.JitExitSite = 0;
            if (s.PC != _jitSitePc || JitCodeClears != _jitSiteClears
                || ((s.Csrs.Mstatus & JitContextBits) | s.PrivMode) != _jitSiteContext) return;
            nint entry = _jitBlocks!.Slot(s.PC).ChainEntry;
            if (entry == 0) return;
            ExecutableMemory code = _jitCode!;
            nint from = code.Start + site;
            Span<byte> jump = stackalloc byte[5];
            X64Block.JumpTo(from, entry, jump);
            code.Patch(from, jump);
            JitExitsPatched++;
        }
    }
}
