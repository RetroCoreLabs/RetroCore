//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

/*
    Reference:
        https://en.wikipedia.org/wiki/Intel_8086
        https://en.wikipedia.org/wiki/Intel_8088

        Intel 8086 Family User's Manual — October 1979
        https://archive.org/details/bitsavers_intel80868g_2105383

        Opcode chart with ModR/M + cycle counts:
        https://www.pastraiser.com/cpu/i8086/i8086_opcodes.html

        Per-instruction spec:
        https://www.felixcloutier.com/x86/index.html

    Cross-reference C / Rust implementations:
        8086tiny — MIT-licensed minimal C reference
        MartyPC — modern Rust reference with test vectors
        Fake8086 — Mike Chambers (PCem-style)

    Conformance suite:
        https://github.com/SingleStepTests/8088 — 10000 tests per opcode
        (the v2 data set is kept outside the source code, in
         TestData/SingleStep8088 in the RetroCore data folder; the harness in
         this package's Tests/Functional/ wires it through the new NuGet CPU.)
*/

using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.CPU.Intelx86.Decode;
using RetroCore.CPU.Intelx86.Disassembler;
using RetroCore.CPU.Intelx86.Translation;
using Insn = RetroCore.CPU.Intelx86.Instructions.Instructions;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Supplies the interrupt vector during a maskable-interrupt acknowledge
    /// (INTA) cycle. On a PC the machine wires this to its 8259 PIC's
    /// GetInterruptVector, which moves the request from the IRR to the ISR and
    /// returns the programmed vector.
    /// </summary>
    /// <returns>The 8-bit interrupt vector to dispatch through the IVT.</returns>
    public delegate byte InterruptAcknowledgeHandler();

    /// <summary>
    /// Host hook invoked on a SOFTWARE interrupt (the <c>INT imm8</c> opcode
    /// <c>0xCD</c>) BEFORE the FLAGS/CS/IP push + IVT vectoring takes place.
    /// This is the x86 analogue of the MOS6502 KERNAL PC-trap: it lets a
    /// machine service a BIOS call (e.g. INT 13h fixed-disk) entirely in C#,
    /// reading and writing the live CPU registers via
    /// <see cref="Cpu8086.Registers"/>, then return control to the caller as
    /// if a real BIOS handler had run and executed an <c>IRET</c>.
    /// </summary>
    /// <remarks>
    /// The handler is called only from the software <c>INT n</c> path — it is
    /// deliberately NOT called for the one-byte breakpoint <c>INT 3</c>
    /// (<c>0xCC</c>), <c>INTO</c> (<c>0xCE</c>), CPU faults, NMI, or the
    /// maskable hardware-IRQ acknowledge. When the handler returns
    /// <c>true</c> the interrupt is considered fully serviced: the CPU skips
    /// the IVT entry entirely and simply continues at the instruction after
    /// the <c>INT</c>, leaving CS:IP and FLAGS exactly as they were after the
    /// fetch (with whatever register/flag changes the handler made). Because
    /// no FLAGS frame is pushed or popped, the handler reports its
    /// success/failure to the caller by writing <see cref="CpuState8086.CF"/>
    /// directly — the live CF is what the caller observes immediately after
    /// the <c>INT</c>. When the handler returns <c>false</c> the interrupt is
    /// dispatched normally through the IVT (so e.g. floppy INT 13h falls
    /// through to the real BIOS handler).
    /// </remarks>
    /// <param name="vector">The software interrupt vector (the immediate byte of <c>INT imm8</c>).</param>
    /// <returns><c>true</c> when the interrupt was fully handled in C# (skip IVT vectoring); <c>false</c> to dispatch normally.</returns>
    public delegate bool SoftwareInterruptHandler(byte vector);

    /// <summary>
    /// Raised once when the CPU enters SHUTDOWN — a fault raised while it was
    /// delivering #DF (the "triple fault", Intel SDM Vol 3A §6.15). The CPU
    /// has already set <see cref="CpuState8086.Shutdown"/> and stopped
    /// executing when this fires. A PC/AT board wires shutdown to the CPU
    /// reset line, so the machine's handler normally calls
    /// <see cref="Cpu8086.Reset"/> (it is safe to do so from inside the
    /// handler: nothing in the aborted instruction touches CPU state after
    /// the callback returns).
    /// </summary>
    public delegate void CpuShutdownHandler();

    /// <summary>
    /// Intel 8086 / 8088 CPU — entry point for the
    /// <c>RetroCore.CPU.Intelx86</c> package. Inherits
    /// <see cref="CpuBase"/>, owns strongly-typed fields for its
    /// <see cref="Intel8086Registers"/> and <see cref="Intel8086Disassembler"/>,
    /// and declares its architectural metadata via <see cref="CpuDescriptionAttribute"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Option-E plug-in wired from day one.</b> The constructor installs a
    /// <see cref="RealModeSegmenter"/> as <see cref="CpuState8086.Translator"/>
    /// so <see cref="MemoryAccess"/> uses the three-tier dispatch even on
    /// CPU-only tests. Machines that want a different translator
    /// (a hypothetical 80286-protected-mode follow-up) call
    /// <see cref="AttachTranslator"/> after construction.
    /// </para>
    /// <para>
    /// <b>State of the port (initial scaffold).</b> This drop wires the
    /// CPU base, register dual surface, memory-access path, dispatch
    /// table, and disassembler stub. The 256-opcode handler table and
    /// per-instruction tests land in subsequent commits; see the package
    /// <c>TODO.md</c> for status. NOP (<c>0x90</c>) is the one opcode the
    /// scaffold ships handled so the perf gate has something to run.
    /// </para>
    /// </remarks>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 20,
        numericPresentation: "Hex",
        callStackConvention: "StackBased",
        stackRegister: "SP")]
    public sealed class Cpu8086 : CpuBase
    {
        private readonly CpuLevel _level;
        private readonly Intel8086Registers _regs;
        private readonly Intel8086Disassembler _disasm;
        private readonly RealModeSegmenter _segmenter;
        private readonly ProtectedModeSegmenter _protectedSegmenter;

        // The board's A20 line (see CpuState8086.A20ClearMask): 0 while it is high,
        // 0x00100000 while it is held low. Kept here as well as in the state, because a
        // register reset may zero the state and the line belongs to the board, not the CPU.
        private uint _a20ClearMask;

        // The board's paged read window (AttachPagedMemoryWindow), kept here for the same reason:
        // a register reset zeroes the state's reference fields.
        private RetroCore.SystemBus.PagedMemoryWindow? _pagedMemory;

        // The debugger that watches the program's data (WatchLogicalAccesses), or null.
        private MemoryAccessedHandler? _dataWatcher;

        // The fitted floating-point unit (FitMathUnit), kept here for the same reason: a register
        // reset zeroes the state's reference fields. Null when none is fitted.
        private MathUnit.X87MathUnit? _mathUnit;

        // The 486's cache and write buffers (MemoryBusTiming); kept here because a reset clears the state.
        private IMemoryBusTiming? _memoryBusTiming;
        private CycleTiming.MemoryClock486? _memoryClock;

        // Per-instance dispatch table populated for the requested CpuLevel
        // at construction. Wave 4.5b.1 moved this off a shared static so
        // 8086 keeps POP CS at 0x0F while 80286+ gets OpTwoByteEscape, and
        // so the 8088 RET aliases at 0xC0/0xC1/0xC8/0xC9 don't bleed into
        // 80186+ instances (where those slots are shift-by-imm8 / ENTER /
        // LEAVE). ~2 KB of references per instance; one indirection on the
        // hot path (field load + array index — JIT folds both into a
        // single addressing-mode operation).
        private readonly DispatchTable _table;

        // Per-CPU default operand / address size, captured at construction
        // and re-applied at the top of every ExecuteOne so the previous
        // instruction's 0x66 / 0x67 prefix never leaks forward. Both are 2
        // on every silicon variant we model — real-mode reset always boots
        // in 16-bit operand / 16-bit address mode regardless of generation.
        // 80386+ protected-mode 32-bit code path will adjust these via a
        // CpuMode promotion in Wave 4.5b. Stored as bytes so the per-
        // instruction reset is a single byte write.
        private readonly byte _defaultOperandSize = 2;
        private readonly byte _defaultAddressSize = 2;

        /// <summary>Silicon variant — Intel 8086 or Intel 8088 (software-identical).</summary>
        public CpuLevel Level => _level;

        /// <summary>Strongly-typed accessor for the 8086 register file.</summary>
        public Intel8086Registers Registers => _regs;

        /// <summary>
        /// Callback invoked on a maskable-interrupt acknowledge to fetch the
        /// vector from the interrupt controller. Null when no controller is
        /// wired — a pending maskable interrupt then dispatches through vector
        /// 0xFF. The machine sets this to its 8259 PIC's acknowledge path.
        /// </summary>
        public InterruptAcknowledgeHandler? OnInterruptAcknowledge { get; set; }

        /// <summary>
        /// Optional host hook for HLE servicing of software interrupts
        /// (<c>INT imm8</c>). Null by default — when set, the software
        /// <c>INT n</c> path consults it before vectoring through the IVT.
        /// See <see cref="SoftwareInterruptHandler"/> for the full contract.
        /// The machine wires this to its BIOS-callback servicer (e.g. the
        /// PC/XT INT 13h fixed-disk handler in HLE mode).
        /// </summary>
        public SoftwareInterruptHandler? OnSoftwareInterrupt { get; set; }

        /// <summary>
        /// Phase 2 (2026-09-06) — fired when the CPU enters shutdown after a
        /// triple fault. See <see cref="CpuShutdownHandler"/>. Null when no
        /// machine is listening — the CPU then just stays in shutdown (an
        /// <see cref="ExecuteOne"/> that retires nothing) until <see cref="Reset"/>.
        /// </summary>
        public CpuShutdownHandler? OnShutdown { get; set; }

        /// <summary>
        /// The board's I/O bus timing: the clocks each IN, OUT, INS or OUTS port access takes
        /// beyond the zero wait state bus cycle in the instruction's own clock count. Null (the
        /// default) when the board has none: a port access then adds nothing. A processor reset
        /// keeps it. See <see cref="IIoBusTiming"/>.
        /// </summary>
        public IIoBusTiming? IoBusTiming { get; set; }

        /// <summary>
        /// The board's memory timing: the clocks of a read and of a write on the 486's bus. Null (the
        /// default) when the board does not say: every access then takes what Intel's clock count holds
        /// for a cache hit. Only the 80486 uses it. See <see cref="IMemoryBusTiming"/>.
        /// </summary>
        public IMemoryBusTiming? MemoryBusTiming
        {
            get => _memoryBusTiming;
            set
            {
                _memoryBusTiming = value;
                _memoryClock = value != null && _level >= CpuLevel.Intel80486
                    ? new CycleTiming.MemoryClock486(this, value)
                    : null;
                _regs.State.MemoryClock = _memoryClock;
            }
        }

        /// <summary>
        /// Another bus master, such as a DMA controller, writes to memory: the board drives EADS# and the
        /// 486 drops that line from its cache.
        /// </summary>
        /// <param name="address">Physical address written.</param>
        public void InvalidateCacheLine(uint address)
        {
            _memoryClock?.InvalidateLine(address);
        }

        /// <summary>
        /// TEMPORARY DIAGNOSTIC — fired with every vector dispatched through
        /// <c>Instructions.RaiseInterrupt</c> (CPU exceptions + interrupt entries). Used to
        /// pinpoint which exception a BIOS POST expects but the CPU does not generate.
        /// REMOVE once the diagnosis is done. Static so the static instruction code can reach it.
        /// </summary>
        public static System.Action<byte>? DebugVectorRaised;

        /// <summary>Strongly-typed accessor for the 8086 disassembler.</summary>
        public Intel8086Disassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>The x86 trace line: linear address, CS:EIP, instruction, and the registers at the CPU's width (EAX..ESP and EFLAGS from the 80386 on); see <see cref="Intel8086DisassemblyTracer"/>.</summary>
        /// <returns>A tracer bound to this CPU.</returns>
        public override DisassemblyTracer CreateDisassemblyTracer()
        {
            Intel8086DisassemblyTracer tracer = new Intel8086DisassemblyTracer(this);
            SetTraceHeader(tracer.HeaderLine);
            return tracer;
        }

        /// <summary>The default real-mode segmenter shipped with the CPU package. Always non-null after construction; machines may override via <see cref="AttachTranslator"/>.</summary>
        public RealModeSegmenter Segmenter => _segmenter;

        /// <summary>
        /// The protected-mode segmenter that owns the page-table walk and its
        /// one-entry TLB. Used by <see cref="Translation.SystemMemory"/> to
        /// translate the LINEAR addresses of the descriptor tables, the IDT and
        /// the TSS when CR0.PG = 1 (Intel SDM Vol 3A §3.5.1 / §6.10 / §7.2.1:
        /// GDTR, IDTR, LDTR and TR hold linear bases, so with paging on they go
        /// through the page tables like every other linear address).
        /// </summary>
        internal ProtectedModeSegmenter ProtectedSegmenter => _protectedSegmenter;

        /// <summary>
        /// Per-instance opcode dispatch table. <c>internal</c> rather than
        /// <c>public</c> because the table is an implementation detail of
        /// the hot path; exposed at <c>internal</c> visibility so test
        /// projects can use <c>InternalsVisibleTo</c> to assert per-
        /// CpuLevel filtering happened correctly (e.g., that
        /// <c>Primary[0x60]</c> is the Jcc handler on 8088 and the 80186
        /// placeholder on 80186).
        /// </summary>
        internal DispatchTable Table => _table;

        /// <summary>
        /// Convenience accessor returning the linear physical address of
        /// CS:EIP through the active translator (20-bit in real mode, up to
        /// 32-bit in protected mode). Useful for tests and debugger UI that
        /// want the flat-bus equivalent of the current instruction pointer.
        /// Translates the full 32-bit EIP so the trace / DAP address column
        /// is right for flat 32-bit code above 64 KB; the real-mode fallback
        /// is the classic <c>(CS &lt;&lt; 4) + IP</c> under the A20 mask.
        /// </summary>
        public uint LinearPC
        {
            get
            {
                // Mirror the FetchInstruction path's translator dispatch.
                IAddressTranslator? t = _regs.State.Translator;
                if (t != null && t.Translate(_regs.State.EIP, AccessKind.InstructionFetch, Translation.SegmentRegisterIndex.Tag(_regs.State.CS, Translation.SegmentRegisterIndex.Cs),
                                             out uint pa, out _, out _))
                {
                    return pa;
                }
                return (uint)((_regs.State.CS << 4) + (_regs.State.EIP & CpuState8086.EipMask16)) & _regs.State.RealModeAddressMask;
            }
        }

        /// <summary>
        /// The DAP <c>goto</c>: <paramref name="address"/> is a LINEAR address, as
        /// <see cref="BreakpointAddress"/> and stack frame 0 name code. It becomes EIP =
        /// address - CS base in the CURRENT code segment; CS is never changed, so an address
        /// below the segment base or past its limit (real mode: past 0xFFFF) is refused.
        /// Before 2026-11-22 the goto wrote the linear address into IP (BUGS.md, "x86
        /// debugger: goto sets IP to a linear address").
        /// </summary>
        /// <param name="address">The linear target address.</param>
        /// <param name="error">Why the move was refused; null on success.</param>
        /// <returns>True when EIP was moved.</returns>
        public override bool TryGotoAddress(uint address, out string? error)
        {
            ref CpuState8086 s = ref _regs.State;
            uint segBase;
            uint limit;
            if ((s.CR0 & 0x1u) != 0)
            {
                segBase = s.CsBase;
                limit = s.CsLimit;
            }
            else
            {
                segBase = s.Level >= (byte)CpuLevel.Intel80386
                    ? CpuState8086.RealModeBase(ref s, Translation.SegmentRegisterIndex.Tag(s.CS, Translation.SegmentRegisterIndex.Cs))
                    : (uint)s.CS << 4;
                limit = 0xFFFFu;
            }
            uint offset = address - segBase;
            if (address < segBase || offset > limit)
            {
                error = "goto: 0x" + address.ToString("X8") + " is outside the current code segment (CS="
                    + s.CS.ToString("X4") + ", base 0x" + segBase.ToString("X8") + ", limit 0x" + limit.ToString("X8") + ")";
                return false;
            }
            s.EIP = offset;
            error = null;
            return true;
        }

        /// <summary>
        /// Sets CS:IP to the start of a program that was just loaded.
        /// </summary>
        /// <remarks>
        /// In real mode CS is loaded too. A program file can name the code segment. For a start that is only an
        /// address below 1 MB, IP gets its low 16 bits and CS the rest, so 7C00 hex becomes 0000:7C00. In protected
        /// mode the start must lie in the current code segment, as for <see cref="TryGotoAddress"/>.
        /// </remarks>
        /// <param name="address">
        /// The linear address of the start.
        /// </param>
        /// <param name="codeSegment">
        /// The code segment, or null.
        /// </param>
        /// <param name="error">
        /// Why the start was refused; null on success.
        /// </param>
        /// <returns>
        /// True when CS:IP was set.
        /// </returns>
        public override bool TryStartAddress(uint address, ushort? codeSegment, out string? error)
        {
            ref CpuState8086 s = ref _regs.State;
            if ((s.CR0 & 0x1u) == 0 && (codeSegment.HasValue || address <= 0xFFFFFu))
            {
                Translation.SegmentLoader.Load(ref s, Translation.SegmentRegisterIndex.Cs, codeSegment ?? (ushort)((address >> 16) << 12));
            }
            return TryGotoAddress(address, out error);
        }

        /// <summary>
        /// The address a debugger breakpoint names on this CPU: the LINEAR address of CS:EIP,
        /// the segment base plus EIP, before paging.
        /// </summary>
        /// <remarks>
        /// <para>The program counter of the x86 is IP, an offset inside the code segment
        /// (<see cref="Intel8086Registers.PC"/>), so it cannot name a breakpoint by itself: the
        /// same offset is a different instruction in every segment, and the 16-bit IP cannot
        /// reach code above 64 KB. The 80386's own breakpoint registers DR0-DR3 hold linear
        /// addresses for the same reason ("The linear address associated with a breakpoint",
        /// 80386 Programmer's Reference Manual 1986, section 12.2.1 "Debug Address Registers
        /// (DR0-DR3)"), so a debugger breakpoint names a linear address here too. With paging
        /// off (real mode, and protected mode with CR0.PG = 0) the linear address is the bus
        /// address the disassembler and the trace column show (<see cref="LinearPC"/>).</para>
        /// <para>No page-table walk is made: with paging on the walk sets accessed bits and
        /// writes CR2 on a miss, and a debugger check must not change what the program sees.
        /// The base comes from the same place the instruction fetch takes it: the cached CS
        /// descriptor in protected and virtual-8086 mode; in real mode the cached base on the
        /// 80386 and later, and CS shifted left 4 before that, under the part's address-bus
        /// mask.</para>
        /// </remarks>
        public override uint BreakpointAddress
        {
            get
            {
                ref CpuState8086 s = ref _regs.State;
                if ((s.CR0 & 0x1u) != 0)
                {
                    return s.CsBase + s.EIP;
                }
                uint segBase = s.Level >= (byte)CpuLevel.Intel80386
                    ? CpuState8086.RealModeBase(ref s, Translation.SegmentRegisterIndex.Tag(s.CS, Translation.SegmentRegisterIndex.Cs))
                    : (uint)s.CS << 4;
                uint mask = s.RealModeAddressMask != 0 ? s.RealModeAddressMask : 0x000FFFFFu;
                return (segBase + s.EIP) & mask;
            }
        }

        /// <summary>
        /// Construct an Intel 8086 (or 8088, when <paramref name="level"/> is
        /// specified) wired to <paramref name="systemBus"/>. The constructor
        /// installs a <see cref="RealModeSegmenter"/> as the default
        /// translator so the Option-E three-tier dispatch is live from the
        /// first instruction.
        /// </summary>
        /// <param name="systemBus">System bus the CPU reads memory and I/O through. Must not be null.</param>
        /// <param name="level">Silicon variant. Defaults to <see cref="CpuLevel.Intel8086"/>.</param>
        public Cpu8086(ISystemBus systemBus, CpuLevel level = CpuLevel.Intel8086)
            : base(systemBus)
        {
            _level = level;
            _regs = new Intel8086Registers(level);
            CpuRegisters = _regs;
            // Physical address-bus width: 8086 / 80186 = 20-bit (wraps at 1 MB),
            // 80286 = 24-bit (real-mode HMA range above 1 MB does NOT wrap),
            // 80386+ = 32-bit. See CpuState8086.RealModeAddressMask.
            AddressMask = RealModeMaskFor(level);

            // Wire the bus into the hot-path state struct so MemoryAccess
            // never has to chase a reference through the CPU instance.
            _regs.State.Bus = systemBus;

            // Option-E: install the real-mode segmenter as the default
            // translator. PhysicalBus remains null on CPU-only tests; the
            // flat-bus fallback inside MemoryAccess covers that path.
            _segmenter = new RealModeSegmenter();
            _segmenter.AddressMask = AddressMask;   // the A20 line starts high, so nothing more
            // Phase 1b (2026-09-06): on the 80386+ real-mode addresses go
            // through the cached segment base (hidden descriptor), so the
            // base a protected-mode load installed survives a CR0.PE clear
            // until the register is reloaded — the Bochs rombios depends on
            // it (far jump fetched from 0xF9EAD with CS selector 0x20). Not
            // wired for the 8086 / 80186 / 80286: their real-mode path stays
            // selector << 4 and their corpus numbers must not move.
            if (level >= CpuLevel.Intel80386)
            {
                _segmenter.UseCachedBases(this);
            }
            _protectedSegmenter = new ProtectedModeSegmenter(this);
            _regs.State.Translator = _segmenter;

            // Wave 4.5b.1 — per-instance dispatch table populated for the
            // requested silicon variant. CpuLevel-specific filtering happens
            // here ONCE, never on the hot path.
            _table = new DispatchTable(level);
            _regs.State.DispatchTable = _table;
            _regs.State.OwningCpu = this;

            // Wave 4.5b.2 — pre-compute the PUSH SP quirk adjustment
            // so the PUSH SP hot paths can branch-free decide whether to
            // push the post-decrement SP value (8086 quirk) or the original
            // SP value (80186+ — quirk fixed in silicon).
            _regs.State.PushSpAdjust = (level < CpuLevel.Intel80186) ? (byte)2 : (byte)0;

            // FLAGS reserved-bit baseline: 8086 / 80186 force bits 12–15 to 1
            // (0xF002); 80286+ leave bit 15 at 0 and IOPL / NT unforced (0x0002).
            // SingleStepTests/80286 + /80386 captures confirm bits 12–15 = 0.
            _regs.State.FlagsBaseline = (level < CpuLevel.Intel80286) ? (ushort)0xF002 : (ushort)0x0002;

            // Real-mode linear-address mask (see AddressMask above).
            _regs.State.RealModeAddressMask = AddressMask;

            // Group-2 shift reg=6 is SAL (= SHL) on 80186+, SETMO on 8086/8088.
            _regs.State.ShiftReg6IsSal = level >= CpuLevel.Intel80186;
            // Shift-by-CL count: full 8-bit on 8086/8088, masked to 5 bits on 80186+.
            _regs.State.ShiftCountMask = (level >= CpuLevel.Intel80186) ? (byte)0x1F : (byte)0xFF;
            // Flags after a successful DIV: 80286 rule, 80386+ rule, or unchanged (8086/80186).
            _regs.State.DivFlagsRule = DivFlagsRuleFor(level);

            // Real-mode segment-end straddle: 8086/80186 wrap the offset, 80286+
            // raise #GP(0). See CpuState8086.SegmentLimitFaults.
            _regs.State.SegmentLimitFaults = level >= CpuLevel.Intel80286;

            // Maximum instruction length before #GP(0): no limit on 8086/80186,
            // 10 bytes on 80286, 15 bytes on 80386+. See CpuState8086.MaxInstructionLength.
            _regs.State.MaxInstructionLength = MaxInstructionLengthFor(level);

            // #UD on illegal operand forms exists on 80186+ (8086/8088 have no #UD).
            // MOV CS became #UD only on the 80286. See the two CpuState8086 gates.
            _regs.State.IllegalFormRaisesUd = level >= CpuLevel.Intel80186;
            _regs.State.MovToCsRaisesUd = level >= CpuLevel.Intel80286;
            // FS / GS exist on 80386+ — MOV Sreg to encodings 4/5 is valid only there.
            _regs.State.HasFsGs = level >= CpuLevel.Intel80386;
            // #DE is a fault (push faulting-instruction IP) on 80286+; the
            // 8086/8088 pushed the next-instruction IP.
            _regs.State.DivideErrorPushesStartIp = level >= CpuLevel.Intel80286;
            // BCD adjust (DAA/DAS/AAA/AAS) uses the Intel-standard AX result on
            // 80286+; 8086/8088 reproduce the AMD-D8088 quirk.
            _regs.State.BcdStandardAdjust = level >= CpuLevel.Intel80286;
            // LOCK-prefix validity (#UD on a non-lockable / register-dest form)
            // is enforced on the 80386+; the 8086/8088/80186/80286 accept any
            // LOCK in real mode (verified: gating this at 80286 regressed the
            // 286 corpus by ~29k — the 286 does NOT #UD invalid real-mode LOCK).
            _regs.State.LockUdChecks = level >= CpuLevel.Intel80386;

            // Phase 1 (mode-handling fix): latch the silicon level as a byte so
            // FlagCompute.SetFlagsMasked can apply the generation-specific
            // IOPL/NT rule (286 = protected-mode only, 386+ = real mode too).
            _regs.State.Level = (byte)level;
            // Canonical mode authority starts in real mode (CR0.PE = 0 at reset).
            _regs.State.Pmode = false;
            // 32-bit-EIP Phase 1: the EIP wrap mask starts 16-bit (real mode).
            // Set here AND in Reset() — the mode-gate rule from REMAINING-WORK §X.
            CpuState8086.RefreshEipMask(ref _regs.State);

            _disasm = new Intel8086Disassembler(this, _regs, systemBus);

            // The later 486 DX always has its math unit (CpuLevel.Intel80486DX remarks): fitted
            // here, so no board has to remember it, and FitMathUnit refuses to take it out.
            if (level >= CpuLevel.Intel80486DX)
            {
                FitMathUnit(true);
            }
        }

        /// <summary>
        /// Attach a custom <see cref="IAddressTranslator"/> — used by future
        /// 80286 / 80386 follow-ups that need a different segmentation /
        /// paging strategy. Pair with the concrete
        /// <c>RetroCore.SystemBus.SystemBus</c> instance that
        /// the translator's output addresses are dispatched into.
        /// </summary>
        /// <param name="translator">Translator instance — may be null to revert to the default real-mode segmenter.</param>
        /// <param name="physicalBus">Concrete SystemBus for post-translation dispatch; required when <paramref name="translator"/> is non-default.</param>
        public void AttachTranslator(IAddressTranslator? translator, RetroCore.SystemBus.SystemBus? physicalBus)
        {
            _regs.State.Translator = translator ?? _segmenter;
            _regs.State.PhysicalBus = physicalBus;
        }

        /// <summary>
        /// Give the processor the page table of the board's memory decoder, so a memory read on
        /// the flat bus takes plain memory from it straight while the bus says that is the same
        /// as a bus read; otherwise the read goes through the bus as before.
        /// </summary>
        /// <remarks>
        /// The read reaches the same byte with the same faults: only the walk through the bus,
        /// its mapper and the decoder's <c>ReadByte</c> is skipped, and only where that walk would
        /// end in plain memory with nothing watching. A processor reset keeps the window.
        /// </remarks>
        /// <param name="window">
        /// The window from <see cref="RetroCore.SystemBus.SystemBus.OpenPagedMemoryWindow(uint)"/>,
        /// or null to read everything through the bus.
        /// </param>
        public void AttachPagedMemoryWindow(RetroCore.SystemBus.PagedMemoryWindow? window)
        {
            _pagedMemory = window;
            ConnectMemory();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <para>
        /// The address is the linear one: segment base plus offset, before paging, as in
        /// <see cref="ReadByteForDebugger"/> and in <see cref="BreakpointAddress"/>. The stack, the descriptor and
        /// interrupt tables and the task state segment are data too. The bytes of an instruction and the page tables
        /// are not. Memory timing, the TLB and the code block of the 486 are the same with and without a watcher.
        /// </para>
        /// <para>
        /// Refused with a physical bus attached (<see cref="AttachTranslator"/>): its accesses do not go through the
        /// bus the watcher stands in front of. No machine attaches one.
        /// </para>
        /// </remarks>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            if (handler != null && _regs.State.PhysicalBus != null) return false;
            _dataWatcher = handler;
            _protectedSegmenter.ForgetUsedEntries();
            ConnectMemory();
            return true;
        }

        // The ways to memory. While a debugger watches the data the window is closed, so every access goes over the
        // bus, and the data goes through the object that reports it.
        private void ConnectMemory()
        {
            _regs.State.Bus = Bus;
            _regs.State.DataBus = DataBusFor(_dataWatcher != null ? ReportData : null);
            _regs.State.PagedMemory = _dataWatcher == null ? _pagedMemory : null;
        }

        private void ReportData(uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type)
            => _dataWatcher?.Invoke(_protectedSegmenter.LinearOfLastAccess(address), space, value, isWrite, region, type);

        /// <summary>
        /// Reads the byte the program sees at a LINEAR address, for the debugger: through the page tables
        /// when paging is on, 0xFF on a page that is not present.
        /// </summary>
        /// <remarks>
        /// The linear address (segment base plus offset, before paging) is also what
        /// <see cref="BreakpointAddress"/> and the disassembly use. The look changes nothing: see
        /// <see cref="ProtectedModeSegmenter.PeekLinearForDebugger"/>.
        /// </remarks>
        /// <param name="address">The linear address.</param>
        /// <returns>The byte.</returns>
        public override byte ReadByteForDebugger(uint address) => ProtectedSegmenter.PeekLinearByteForDebugger(address);

        /// <summary>
        /// Reads the byte at a PHYSICAL address for the debugger, whatever the page tables say.
        /// </summary>
        /// <param name="address">The physical address.</param>
        /// <param name="value">The byte there.</param>
        /// <returns>Always true.</returns>
        public override bool TryReadPhysicalByteForDebugger(uint address, out byte value)
        {
            value = MemoryAccess.PeekBus(ref _regs.State, address);
            return true;
        }

        /// <summary>
        /// Writes a byte for the debugger, and drops the code block the 486 is executing, so a byte patched
        /// into it is seen at the next instruction.
        /// </summary>
        /// <remarks>
        /// A write by the program or by DMA into that block is not seen before the next jump, as on the chip;
        /// a person who patches a stopped program means the next instruction.
        /// </remarks>
        /// <param name="address">
        /// The linear address, taken through the page tables as in <see cref="ReadByteForDebugger"/>; the write
        /// is dropped on a page that is not present.
        /// </param>
        /// <param name="value">The byte to store.</param>
        public override void WriteByteForDebugger(uint address, byte value)
        {
            if (!ProtectedSegmenter.PeekLinearForDebugger(address, out uint physical)) return;
            base.WriteByteForDebugger(physical, value);
            MemoryAccess.DropFetchBlock(ref _regs.State);
        }

        /// <summary>
        /// The floating-point unit fitted to this processor, or null when there is none.
        /// </summary>
        public MathUnit.X87MathUnit? FloatUnit => _mathUnit;

        /// <summary>
        /// Fit or take out the floating-point unit: on an 80486 this makes the processor an
        /// i486 DX (the unit on the chip) instead of the i486 SX.
        /// </summary>
        /// <remarks>
        /// <para>The 486 SX is the 486 DX with its math unit not working (i486 Programmer's
        /// Reference Manual 1992, section 10.2: "The FSTCW instruction will give a value of FFFFh
        /// for the Intel486 SX"), so the math unit is a fitted-or-not part of the 486 here, not a
        /// separate processor type. Both are the early parts the 1992 manual describes: no CPUID.
        /// The unit is put in its reset state when fitted. Only the 80486 has one modelled (the
        /// 80387 and 80287 coprocessors differ in their details and are not modelled).</para>
        /// </remarks>
        /// <param name="fitted">
        /// True to fit the unit, false to take it out.
        /// </param>
        /// <exception cref="System.InvalidOperationException">
        /// The processor is not an 80486.
        /// </exception>
        public void FitMathUnit(bool fitted)
        {
            if (!fitted)
            {
                // The later 486 DX answers CPUID with "bit 0 = FPU" (SL Enhanced Intel486
                // data sheet addendum, 241696-002, November 1993, section 5.4.1, page 2-756),
                // so it cannot be without its unit.
                if (_level >= CpuLevel.Intel80486DX)
                {
                    throw new System.InvalidOperationException("The later 486 DX (the one with CPUID) always has its floating-point unit; pick the early 486 for a processor without one.");
                }
                _mathUnit = null;
                _regs.State.FloatUnit = null;
                return;
            }
            if (_level < CpuLevel.Intel80486)
            {
                throw new System.InvalidOperationException("Only the 80486 has a floating-point unit modelled (the i486 DX); the 80287 and 80387 coprocessors are not.");
            }
            _mathUnit ??= new MathUnit.X87MathUnit();
            _mathUnit.ClearRegisters();
            _mathUnit.Reset();
            _regs.State.FloatUnit = _mathUnit;
        }

        /// <summary>
        /// Drive the board's A20 line: high lets address bit 20 through, low holds it at 0 on
        /// every physical address the processor puts on the bus.
        /// </summary>
        /// <remarks>
        /// The IBM PC/AT gates address line 20 between the processor and the board, from the 8042
        /// output port bit 1 and, on later boards, port 92h bit 1; the i486 takes the same gate as
        /// its A20M# input. See <see cref="CpuState8086.A20ClearMask"/> for where it applies. The
        /// line starts high and a processor reset leaves it alone.
        /// </remarks>
        /// <param name="high">
        /// True to let address bit 20 through; false to hold it at 0.
        /// </param>
        public void SetA20Line(bool high)
        {
            _a20ClearMask = high ? 0u : 0x00100000u;
            _regs.State.A20ClearMask = _a20ClearMask;
            _segmenter.AddressMask = AddressMask & ~_a20ClearMask;
        }

        /// <summary>
        /// Phase C-5 (2026-05-18) — called by the CR0 write paths
        /// (<c>MOV CR0, r32</c> / <c>LMSW</c>) after the new CR0 value has
        /// landed in <see cref="CpuState8086.CR0"/>. Inspects the PE bit
        /// (bit 0) and installs the matching translator: real-mode
        /// segmenter when PE = 0, protected-mode segmenter when PE = 1.
        /// Idempotent — calling with the same PE state does no work.
        /// </summary>
        /// <remarks>
        /// The translator field on <see cref="CpuState8086"/> is read on
        /// every memory access; swapping it on PE flip is the cleanest
        /// way to keep the hot path branch-free. Machines that have
        /// installed a custom translator via <see cref="AttachTranslator"/>
        /// override this default switch — we only flip between the two
        /// built-in segmenters, never replace a third-party translator.
        /// Phase 1b (2026-09-06): this handler must NOT touch the shadow
        /// descriptors (bases / limits). On silicon a CR0 write leaves the
        /// hidden parts alone; only a segment-register load rewrites them
        /// (Intel SDM Vol 3A §9.9.2; dosbox-x <c>CPU_SET_CRX</c> never
        /// writes <c>Segs.phys[]</c>). The 80386+ real-mode segmenter reads
        /// those shadows, which is how the Bochs rombios' far jump after
        /// <c>mov cr0,eax</c> is fetched from the still-cached 0xF0000 base.
        /// </remarks>
        public void OnCr0Changed()
        {
            bool peSet = (_regs.State.CR0 & 0x1u) != 0;
            // Single mode authority (docs/protected-mode.md Finding 4):
            // CR0.PE is reflected into the canonical Pmode flag in exactly this
            // one place. Every mode decision reads Pmode; the translator swap
            // below is a performance MIRROR of it, never a second source.
            _regs.State.Pmode = peSet;
            // The EIP wrap mask depends on Pmode as well as the CS shadow's D
            // bit: clearing PE (back to real mode) must drop to the 16-bit
            // mask even before the far jump reloads CS.
            CpuState8086.RefreshEipMask(ref _regs.State);
            IAddressTranslator desired = peSet ? _protectedSegmenter : (IAddressTranslator)_segmenter;
            // Only flip if the current translator is one of OUR built-ins
            // — leave a third-party translator alone.
            IAddressTranslator? current = _regs.State.Translator;
            if (current == _segmenter || current == _protectedSegmenter)
            {
                _regs.State.Translator = desired;
            }
        }

        /// <summary>
        /// Phase C-5b (2026-05-18) — called by the <c>MOV CR3, r32</c>
        /// handler after the new CR3 value has been stored. Flushes the
        /// protected-mode segmenter's software TLB so the next access
        /// walks the page tables under the new page-directory base. Per
        /// Intel SDM Vol 3A §4.10.4.1, every CR3 write invalidates all
        /// non-global TLB entries.
        /// </summary>
        public void OnCr3Changed()
        {
            _protectedSegmenter.Flush(FlushScope.All, context: 0, virtualAddr: 0);
        }

        /// <summary>
        /// Phase C-5b — called by the INVLPG handler (<c>0x0F 0x01 /7</c>)
        /// to invalidate the TLB entry for a single linear address.
        /// </summary>
        public void InvalidatePage(uint linearAddr)
        {
            _protectedSegmenter.Flush(FlushScope.ByVirtualAddress, context: 0, virtualAddr: linearAddr);
        }

        /// <summary>
        /// Deliver an NMI or a maskable IRQ at an instruction boundary. The IDT
        /// gate, the target code descriptor and the TSS stack pointers are read
        /// through <see cref="Translation.SystemMemory"/>, which throws #PF when
        /// paging is on and one of those pages is absent. That fault is raised
        /// against the interrupted context (EIP already names the next
        /// instruction, so nothing is rewound). Intel SDM Vol 3A §6.15 Table
        /// 6-5: an interrupt is benign, so a page fault during its delivery is
        /// delivered on its own, not as #DF.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="vector">The vector to deliver.</param>
        private static void DeliverExternal(ref CpuState8086 s, byte vector)
        {
            try
            {
                Insn.RaiseExternalInterrupt(ref s, vector);
            }
            catch (Cpu8086FaultException fault)
            {
                Insn.RaiseFault(ref s, fault.Vector, fault.ErrorCode, fault.HasErrorCode);
            }
        }

        /// <summary>
        /// Deliver a trap-class exception (the single-step debug trap) after an instruction
        /// has finished.
        /// </summary>
        /// <remarks>
        /// EIP already names the next instruction, which is the return address a trap saves
        /// (i486 PRM 1992, section 9.9.1). It is not an external event, so a #GP or #NP from
        /// an unusable IDT gate carries no EXT bit. A fault while reading the gate or the
        /// handler's descriptors is delivered on its own, as for an external interrupt.
        /// </remarks>
        /// <param name="s">
        /// CPU state.
        /// </param>
        /// <param name="vector">
        /// The vector to deliver.
        /// </param>
        private static void DeliverTrap(ref CpuState8086 s, byte vector)
        {
            try
            {
                Insn.RaiseInterrupt(ref s, vector);
            }
            catch (Cpu8086FaultException fault)
            {
                Insn.RaiseFault(ref s, fault.Vector, fault.ErrorCode, fault.HasErrorCode);
            }
        }

        /// <summary>
        /// Resolve the physical address-bus mask for a silicon level: 20-bit
        /// (<c>0x000FFFFF</c>) for 8086 / 8088 / 80186, 24-bit
        /// (<c>0x00FFFFFF</c>) for the 80286, 32-bit (<c>0xFFFFFFFF</c>) for
        /// 80386 and later.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The real-mode linear-address mask for <paramref name="level"/>.</returns>
        private static uint RealModeMaskFor(CpuLevel level)
        {
            if (level < CpuLevel.Intel80286) return 0x000FFFFFu;
            if (level < CpuLevel.Intel80386) return 0x00FFFFFFu;
            return 0xFFFFFFFFu;
        }

        /// <summary>
        /// Resolve which rule sets the "undefined" flags after a successful
        /// DIV (see <see cref="CpuState8086.DivFlagsRule"/>): 0 = unchanged
        /// (8086 / 8088 / 80186), 1 = 80286, 2 = 80386 and later.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The rule number for <paramref name="level"/>.</returns>
        private static byte DivFlagsRuleFor(CpuLevel level)
        {
            if (level < CpuLevel.Intel80286) return 0;
            if (level < CpuLevel.Intel80386) return 1;
            return 2;
        }

        /// <summary>
        /// Resolve the maximum instruction length (in bytes) for a silicon
        /// level before the CPU raises #GP(0): 0 (no limit) on 8086 / 80186,
        /// 10 on the 80286, 15 on the 80386 and later. The 8086 / 80186 will
        /// execute an arbitrarily long redundant-prefix run; the 80286
        /// introduced the 10-byte ceiling and the 80386 relaxed it to 15.
        /// </summary>
        /// <param name="level">Silicon variant.</param>
        /// <returns>The maximum instruction length for <paramref name="level"/>, or 0 for no limit.</returns>
        private static byte MaxInstructionLengthFor(CpuLevel level)
        {
            if (level < CpuLevel.Intel80286) return 0;
            if (level < CpuLevel.Intel80386) return 10;
            return 15;
        }

        /// <summary>Hardware-reset the CPU — clears IRQ latch, stop mode, counters in <see cref="CpuBase"/>, then resets the 8086 register file.</summary>
        public override void Reset()
        {
            base.Reset();
            _regs.ResetRegs();
            CycleTiming.ExtraClocks486.StartAfresh(ref _regs.State);
            ConnectMemory();
            _regs.State.MemoryClock = _memoryClock;
            _memoryClock?.Reset();
            // The math unit is reset with the processor (RESET reaches both on the i486 DX).
            _regs.State.FloatUnit = _mathUnit;
            _mathUnit?.Reset();
            _regs.State.Translator ??= _segmenter;
            // Re-wire the per-instance dispatch table reference after a
            // ResetRegs() that may have zeroed the struct's reference fields.
            _regs.State.DispatchTable = _table;
            _regs.State.OwningCpu = this;
            // Re-latch the PUSH SP quirk adjustment for the CPU's silicon
            // variant — ResetRegs() may have zeroed the struct value-type
            // fields. See <see cref="CpuState8086.PushSpAdjust"/>.
            _regs.State.PushSpAdjust = (_level < CpuLevel.Intel80186) ? (byte)2 : (byte)0;
            // Re-latch the FLAGS reserved-bit baseline (ResetRegs may have
            // zeroed the struct value fields). See the constructor for the
            // 8086 (0xF002) vs 80286+ (0x0002) rationale.
            _regs.State.FlagsBaseline = (_level < CpuLevel.Intel80286) ? (ushort)0xF002 : (ushort)0x0002;
            // Re-latch the real-mode address mask (ResetRegs may have zeroed it).
            _regs.State.RealModeAddressMask = AddressMask;
            // The A20 line is the board's, so a processor reset keeps it as the board drives
            // it; the real-mode segmenter's output is a physical address and takes it too.
            _regs.State.A20ClearMask = _a20ClearMask;
            _segmenter.AddressMask = AddressMask & ~_a20ClearMask;
            // Re-latch the shift reg=6 SAL-vs-SETMO selector (80186+ = SAL).
            _regs.State.ShiftReg6IsSal = _level >= CpuLevel.Intel80186;
            // Re-latch the shift-by-CL count mask (5 bits on 80186+, else 8).
            _regs.State.ShiftCountMask = (_level >= CpuLevel.Intel80186) ? (byte)0x1F : (byte)0xFF;
            // Re-latch the DIV flag rule (see CpuState8086.DivFlagsRule).
            _regs.State.DivFlagsRule = DivFlagsRuleFor(_level);
            // Re-latch the real-mode segment-end straddle fault selector (80286+).
            _regs.State.SegmentLimitFaults = _level >= CpuLevel.Intel80286;
            // Re-latch the maximum instruction length (10 on 286, 15 on 386+, else none).
            _regs.State.MaxInstructionLength = MaxInstructionLengthFor(_level);
            // Re-latch the illegal-operand-form #UD gate (80186+) and the
            // separate MOV CS #UD gate (80286+).
            _regs.State.IllegalFormRaisesUd = _level >= CpuLevel.Intel80186;
            _regs.State.MovToCsRaisesUd = _level >= CpuLevel.Intel80286;
            _regs.State.HasFsGs = _level >= CpuLevel.Intel80386;
            _regs.State.DivideErrorPushesStartIp = _level >= CpuLevel.Intel80286;
            _regs.State.BcdStandardAdjust = _level >= CpuLevel.Intel80286;
            _regs.State.LockUdChecks = _level >= CpuLevel.Intel80386;
            // Phase 1 (mode-handling fix): re-latch the silicon level byte and
            // the canonical mode flag (OnCr0Changed below re-derives Pmode from
            // the reset CR0.PE, but set a safe default here first).
            _regs.State.Level = (byte)_level;
            _regs.State.Pmode = false;
            // 32-bit-EIP Phase 1: back to the 16-bit wrap mask on reset (real
            // mode, CS shadow re-primed below). OnCr0Changed refreshes it again.
            CpuState8086.RefreshEipMask(ref _regs.State);

            // Phase C-2 (2026-05-18) — system-register reset values.
            //
            // CR0 = 0xFFF0 preserves the legacy real-mode CR0 image used by
            // both 8086 family compatibility code AND the existing Phase B
            // tests (Smsw_0F01_4_ReturnsRealModeImage / MovRegFromCr0_0F20_
            // ReturnsRealModeCr0Image both assert this value). PE bit (0) is
            // clear so we stay in real mode; bits 4..15 set matches the
            // 80286 silicon reset image documented in Intel SDM Vol 3A §9.1.1.
            // True 80386 silicon resets CR0 to 0x00000010 (ET=1 only) but
            // 0xFFF0 has been the codebase convention since the legacy
            // Emulated.HW port and we keep it on 80386/80486 too for parity.
            //
            // DR6 = 0xFFFF0FF0 / DR7 = 0x00000400 are the silicon-accurate
            // 80386+ debug-register reset values (Intel SDM Vol 3B §17.2.4).
            // They are read only via MOV r,DR (wired 80386+) so the values
            // are inert on 8086/80186/80286.
            _regs.State.CR0 = 0x0000FFF0u;
            // The 486 is different: its manual defines every bit. i486 Programmer's Reference
            // Manual (1992), Figure 10-2 "Contents of the CR0 Register After Reset": CD = 1 and
            // NW = 1 (cache off, not write-through), ET = 1 ("This bit is one", section on ET),
            // every other bit 0, so 60000010h. The 386 manual (Figure 10-2) leaves bits 5 to 30
            // UNDEFINED, which is why the 286-style image above stays on the 386: real BIOS code
            // tells the two apart by it (the AMI 11/11/92 BIOS for the CS4031 board runs SMSW AX
            // and takes AH zero as a 486; with FFF0h it named the 486 "80386DX"). CD and NW
            // switch the cache of CycleTiming.MemoryClock486 off.
            if (_level >= CpuLevel.Intel80486)
            {
                _regs.State.CR0 = 0x60000010u;
            }
            _regs.State.CR2 = 0u;
            _regs.State.CR3 = 0u;
            _regs.State.CR4 = 0u;
            // The later 486 DX leaves reset with its signature in EDX: "The upper byte of DX
            // (DH) will contain 04 and the lower byte of DX (DL) will contain a CPU
            // type/stepping identifier" (SL Enhanced Intel486 data sheet addendum, 241696-002,
            // November 1993, section 5.4, page 2-755), and "The value returned in EAX after
            // CPUID instruction execution is identical to the value loaded into EDX upon device
            // reset" (section 5.4.1, page 2-756). The stepping digit is not Intel's: see
            // Instructions.CpuidVersion486DX. The ID flag is 0 here, as ResetRegs cleared the
            // flags: "This bit is reset to zero upon device reset (RESET or SRESET)" (page 2-755).
            // The other levels keep the 0 ResetRegs left in EDX; what the 80386 and the early
            // 486 put there is not modelled (BUGS.md).
            if (_level >= CpuLevel.Intel80486DX)
            {
                _regs.State.EDX = Instructions.Instructions.CpuidVersion486DX;
            }
            _regs.State.DR6 = 0xFFFF0FF0u;
            _regs.State.DR7 = 0x00000400u;

            // Phase 0 (mode-handling fix, Finding 7) — descriptor-table reset
            // limits. Real 80286/80386 silicon resets IDTR to base 0 / limit
            // 0x3FF (the 256-vector real-mode IVT image) and GDTR to base 0 /
            // limit 0xFFFF. ResetRegs zeroed both; without the 0x3FF IDT limit
            // the first protected-mode exception falls into the degraded
            // "no IDT wired" fallback instead of the real IDT path.
            // dosbox-x: cpu.cpp:3641-3642.
            _regs.State.IdtrBase = 0u;
            _regs.State.IdtrLimit = 0x3FF;
            _regs.State.GdtrBase = 0u;
            _regs.State.GdtrLimit = 0xFFFF;

            // Phase C-4 (2026-05-18) — populate the segment-descriptor
            // shadow cache for the reset segment values. ResetRegs above
            // wrote CS=0xFFFF and SS/DS/ES/FS/GS=0 directly into the
            // selector fields, which left the shadow Base/Limit/Access
            // at default-zero. SegmentLoader.Load with CR0.PE=0 (we just
            // set CR0=0xFFF0 — PE bit clear) installs the real-mode
            // synthetic descriptors (base = selector<<4, limit = 0xFFFF,
            // access = 0x93). Required by the Phase C-5 segmenter so the
            // first instruction fetch at FFFF:0000 finds CsBase = 0xFFFF0.
            //
            // Phase 1b (2026-09-06): the reset limits are set here EXPLICITLY
            // because on the 80386+ a real-mode load keeps the cached limit
            // (unreal mode), and ResetRegs() zeroed the whole struct. Real
            // silicon resets every hidden limit to 0xFFFF; dosbox-x does the
            // same in its reset block ("reboot from OS/2 causes boot process
            // to fail unless we do this": Segs.limit[cs..ss] = 0xFFFF,
            // cpu.cpp). Pre-386 parts overwrite these in LoadRealMode anyway.
            _regs.State.CsLimit = 0xFFFFu;
            _regs.State.DsLimit = 0xFFFFu;
            _regs.State.EsLimit = 0xFFFFu;
            _regs.State.SsLimit = 0xFFFFu;
            _regs.State.FsLimit = 0xFFFFu;
            _regs.State.GsLimit = 0xFFFFu;
            Translation.SegmentLoader.Load(ref _regs.State, 1, _regs.State.CS);
            Translation.SegmentLoader.Load(ref _regs.State, 3, _regs.State.DS);
            Translation.SegmentLoader.Load(ref _regs.State, 0, _regs.State.ES);
            Translation.SegmentLoader.Load(ref _regs.State, 2, _regs.State.SS);
            Translation.SegmentLoader.Load(ref _regs.State, 4, _regs.State.FS);
            Translation.SegmentLoader.Load(ref _regs.State, 5, _regs.State.GS);
            // SegmentLoader.Load(SS) flipped InterruptInhibit; the 8086
            // errata only intends the inhibit for runtime SS writes, not
            // reset state. Clear it after the priming loop.
            _regs.State.InterruptInhibit = false;
            // RESET abandons a REP string instruction that stopped between repetitions.
            _regs.State.RepContinuing = false;
            _regs.State.RepPaused = false;

            // Phase C-5: reset CR0 has PE=0, so install the real-mode
            // segmenter. This is a no-op when ResetRegs() already nulled
            // Translator (the ??= path above set _segmenter), but matters
            // if a custom translator was installed via AttachTranslator —
            // Reset() should not silently smash that. OnCr0Changed only
            // flips between our two built-in segmenters; third-party
            // translators stay attached.
            OnCr0Changed();
        }

        /// <summary>
        /// True when the CPU goes straight on with the next instruction: it is not halted, not shut down and
        /// not in the middle of a repeated string instruction, no interrupt is waiting, and the last
        /// instruction holds none off. One test for a machine's run loop, which looks closer only when it is
        /// false.
        /// </summary>
        public bool IsBoundaryClear
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _regs.State.BoundaryFields == 0;
        }

        /// <summary>
        /// Assert or release the maskable interrupt request (INTR) line. The
        /// machine wires its 8259 PIC's interrupt-line event here; the request
        /// is serviced before the next instruction when IF is set, dispatching
        /// through the vector returned by <see cref="OnInterruptAcknowledge"/>.
        /// </summary>
        /// <param name="asserted">True while the PIC is asserting an unmasked interrupt, false when it is released.</param>
        public void SetInterruptLine(bool asserted) => _regs.State.IntrPending = asserted;

        /// <summary>
        /// Latch a non-maskable interrupt (NMI). NMI is serviced before the
        /// next instruction regardless of IF, dispatching through IVT vector 2.
        /// </summary>
        /// <param name="asserted">True to latch an NMI; false is ignored (NMI is edge-latched, cleared on service).</param>
        public void SetNmiLine(bool asserted)
        {
            if (asserted) _regs.State.NmiPending = true;
        }

        /// <summary>
        /// Retire exactly one 8086 instruction. <b>Scaffold implementation —
        /// minimal prefix loop + primary-table dispatch only.</b> The full
        /// fetch-decode-execute pipeline (ModR/M decode, EA computation,
        /// per-instruction handlers) lands in subsequent commits.
        /// </summary>
        /// <returns>Cycles consumed by this instruction — v1 always 1.</returns>
        /// <remarks>
        /// Almost every instruction follows the one before it with nothing in between: no interrupt, no
        /// debugger, no trap. Those run here, in one straight piece, after three tests that say so; the
        /// others go to <see cref="ExecuteWithBoundary"/>. Both are put together from the same parts.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            ref CpuState8086 s = ref _regs.State;
            if (s.BoundaryFields != 0 || s.TF || IsObserved)
            {
                return ExecuteWithBoundary(ref s);
            }
            try
            {
                byte defaultSize = BeginInstruction(ref s, continuing: false);
                byte opcode = FetchOpcode(ref s, defaultSize);
                s.CurrentOpcode = opcode;
                int prefixes = (int)(s.EIP - s.InstructionStartEip) - 1;
                Dispatch(ref s, opcode);
                return FinishInstruction(ref s, opcode, prefixes, continuing: false);
            }
            catch (Cpu8086FaultException fault)
            {
                return FinishFaulted(ref s, fault);
            }
        }

        // The end of an instruction that ExecuteOne ran and that faulted. The number of prefixes is not
        // needed: ExtraClocks486.Add starts afresh after a fault.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int FinishFaulted(ref CpuState8086 s, Cpu8086FaultException fault)
        {
            byte opcode = s.FirstOpcode;
            AbandonInstruction(ref s, fault);
            return FinishInstruction(ref s, opcode, prefixes: 0, continuing: false);
        }

        // ExecuteOne when something is to be done at the instruction boundary, when the single-step flag
        // is set, and when a debugger or a tracer looks at every instruction.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ExecuteWithBoundary(ref CpuState8086 s)
        {
            // ── Shutdown ────────────────────────────────────────────────────
            // A triple fault put the CPU in shutdown (Intel SDM Vol 3A §6.15
            // "#DF"): it fetches nothing and services nothing until RESET#.
            // The machine got OnShutdown when it happened; if it chose not to
            // reset us we sit here. Checked FIRST so not even an NMI wakes the
            // core (the 386+ NMI wake-up is not modelled).
            if (s.Shutdown)
            {
                AccountInstruction(1);
                return 1;
            }

            // ── Debugger breakpoint ─────────────────────────────────────────
            // Checked at the instruction boundary, before an interrupt is taken and
            // before the fetch, the same place the 8080, Z80, 6502, 6809, 68K and
            // RISC-V cores check it. Without a debugger and without a register watch
            // this is a bool test and a null test, both not taken. On a hit the CPU
            // is in StopMode.PAUSED and nothing of this instruction has run; it
            // returns 0 cycles so the machine's run loop sees the stop and returns.
            // The address compared is BreakpointAddress (the linear CS:EIP).
            // Not between two repetitions of a REP string instruction (CpuState8086.RepPaused):
            // the instruction has already started, so its address was already checked.
            // Not while the CPU waits after HLT: CS:EIP then stands on the next instruction,
            // which runs only when an interrupt handler returns to it.
            if (!s.RepContinuing && !s.Halted && CheckBreakpointAndHaltIfHit()) return 0;

            // ── Hardware interrupt servicing ────────────────────────────────
            // Deliver a pending NMI, or an IF-enabled maskable IRQ, before
            // fetching the next instruction — the canonical 8086 entry the
            // RaiseInterrupt path was written for. The machine asserts these via
            // SetNmiLine / SetInterruptLine (the latter wired to its 8259 PIC)
            // and supplies the IRQ vector through OnInterruptAcknowledge (the
            // INTA cycle, which moves the request IRR→ISR on the PIC).
            // The one-instruction hold-off: STI, MOV SS and POP SS set
            // InterruptInhibit, and NO interrupt is taken at the boundary right
            // after them - the next instruction runs first (i486 PRM 1992, STI,
            // 486prm.txt lines 33646-33649; section 9.3, lines 10087-10091). The flag
            // lives for exactly one boundary, so it is read and cleared here. Until
            // 2026-11-09 it was set on every SS load and never read (tests
            // InterruptShadowTests). NMI is held off too: section 9.3 says
            // "interrupts" without excepting NMI.
            // Phase 2 (2026-09-06): both go through RaiseExternalInterrupt so a
            // bad IDT gate reports the EXT bit in its #GP/#NP error code
            // (Intel SDM Vol 3A §6.13, bit 0 = external event). The fault latch
            // is cleared first — this is a new "instruction" boundary.
            bool holdOff = s.InterruptInhibit;
            s.InterruptInhibit = false;
            if ((s.NmiPending || s.IntrPending || s.Halted) && TakeInterruptOrIdle(ref s, holdOff))
            {
                AccountInstruction(1);
                return 1;
            }

            // The rest of a REP string instruction stopped between two repetitions
            // (CpuState8086.RepContinuing): the processor does not fetch or decode it again.
            bool continuing = s.RepContinuing;
            s.RepContinuing = false;
            byte defaultSize = BeginInstruction(ref s, continuing);

            // 32-bit-EIP Phase 1 (2026-09-06): a code-fetch fault (#GP past the
            // CS limit, #PF on a not-present code page) now unwinds via
            // Cpu8086FaultException from INSIDE MemoryAccess.FetchInstruction, so
            // the prefix / opcode fetch below sits in the same try region as the
            // handler dispatch. Before, the fault was delivered inline and the
            // fetch returned 0, so the prefix loop went on to advance the HANDLER
            // EIP by one and dispatch opcode 00 — a second fault, then #DF. Now
            // the whole instruction is abandoned, EIP rewinds to its start and
            // the fault is delivered once (Intel SDM Vol 3A §6.5: faults report
            // the faulting instruction).
            //
            // The tracer and the debugger's call stack (BUGS.md "Debugger call stack, CPUs other
            // than the 6809") name an instruction by its LINEAR address (segment base + EIP, before
            // paging), as the address breakpoints and the disassembler do. It is worked out only
            // for them, and here, before the prefix loop moves EIP.
            // With a tracker attached, a CALL / INT is reported with the stack slot its return
            // address went to, and a RET / IRET with the stack pointer after it, so the tracker
            // drops a subroutine the guest left by moving the stack.
            bool trace = TraceActive;
            ICallStackTracker? callStack = CallStack;
            uint startLinear = 0u;
            bool callCode32 = false;
            if (trace || callStack != null)
            {
                startLinear = BreakpointAddress;
                callCode32 = _disasm.CodeIs32Bit;
            }
            bool opcodeFetched = false;
            bool faulted = false;
            // Single-step: the trap is decided by TF as it was BEFORE this instruction, so the
            // POPF or IRET that sets TF is not itself followed by a trap (i486 PRM 1992,
            // section 11.3.1.4, 486prm.txt lines 12842-12845). See the delivery after the
            // instruction below.
            bool singleStep = s.TF;
            // Primary opcode byte. Stays 0 when the opcode fetch itself faults
            // (the timing lookup below then charges the opcode-00 slot — a
            // harmless approximation for a fault-delivery step).
            byte b = 0;
            int prefixes = 0;
            try
            {
                // The rest of a REP string instruction (continuing above): its bytes are not
                // fetched again. A string that writes over its own instruction bytes does not
                // change the instruction it is running (SingleStepTests/80386 has such cases,
                // 'a32 es rep movsw' with ES:EDI over CS:IP); fetching again decoded the new
                // bytes. EIP goes to the end of the instruction, as its first call left it.
                if (continuing)
                {
                    b = (byte)s.CurrentOpcode;
                    s.EIP = s.RepEndEip;
                }
                else
                {
                    b = FetchOpcode(ref s, defaultSize);
                }

                s.CurrentOpcode = b;
                prefixes = (int)(s.EIP - s.InstructionStartEip) - 1;

                opcodeFetched = true;
                if (trace) Trace(startLinear, b, opcodeFetched, CpuTraceStage.BeforeExecution);

                Dispatch(ref s, b);
            }
            catch (Cpu8086FaultException fault)
            {
                faulted = true;
                if (!continuing) b = s.FirstOpcode;
                AbandonInstruction(ref s, fault);
            }

            if (trace) Trace(startLinear, b, opcodeFetched, CpuTraceStage.AfterExecution);

            if (callStack != null && !faulted && !s.RepContinuing)
            {
                ReportCall(callStack, b, startLinear, callCode32);
            }

            // Single-step trap (interrupt 1): see DeliverSingleStep.
            if (singleStep && !s.RepPaused && !s.FaultRaisedThisInstruction && !s.Shutdown)
            {
                DeliverSingleStep(ref s, b);
            }

            return FinishInstruction(ref s, b, prefixes, continuing);
        }

        // The start of an instruction: what a fault puts back is kept, and what the instruction before it
        // left in the state is cleared. Returns the operand and address size of the code segment, 2 or 4.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte BeginInstruction(ref CpuState8086 s, bool continuing)
        {
            // Capture the logical instruction-start EIP (before the prefix loop
            // advances it) so fault delivery can push the faulting-instruction
            // address — x86 faults save the instruction that faulted, not the
            // next one. Used by BOUND (#BR / register-form #UD), #UD, #DE and
            // the RaiseFault rewind. Full 32 bits: InstructionStartIp is the
            // low-half alias at the same offset.
            s.InstructionStartEip = s.EIP;

            // And the stack pointer: a fault in the middle of an instruction that has
            // already moved ESP (PUSH, CALL, ENTER, PUSHA, ... whose stack write hits a
            // read-only or absent page) must hand the handler the ESP the instruction
            // started with, or the restart pushes a second time and the stack ends up
            // 2 or 4 bytes lower. 80386 Programmer's Reference Manual (1986) §9.8: the
            // saved CS:EIP of a fault names the faulting instruction so it can be
            // restarted; §9.8.12: a stack fault is "restartable in all cases".
            // And every other general register and the flags, put back if the instruction
            // faults (CpuState8086.RestartEax: i486 PRM 1992, section 9.2). ESP is copied with them.
            CpuState8086.SaveRestartState(ref s);

            // Phase 4 (mode-handling fix): the default operand / address size is
            // driven by the current code segment's D/B bit (CsAccess high-byte
            // bit 2 — set by the descriptor's flags G/D nibble). A 32-bit code
            // segment in protected mode defaults to 32-bit operands + addresses;
            // the 0x66 / 0x67 prefixes then flip away from that default. Real
            // mode, 16-bit protected mode, and pre-386 silicon keep the 16-bit
            // default — so the real-mode SingleStepTests are unaffected.
            byte defaultSize = _defaultOperandSize;
            uint eipMaskHigh = 0u;
            if (s.Pmode && _level >= CpuLevel.Intel80386 && ((s.CsAccess >> 8) & 0x04) != 0)
            {
                defaultSize = 4;
                eipMaskHigh = CpuState8086.EipMaskHigh32;
            }
            // 32-bit-EIP Phase 1: the EIP wrap mask is the same D-bit decision,
            // so refresh it here for free (one store). SegmentLoader and
            // OnCr0Changed also refresh it, but a test that pokes CsAccess
            // straight into the shadow would otherwise run with a stale mask.
            s.EipMaskHigh = eipMaskHigh;

            // No prefix of the instruction before (REP, LOCK, a segment, 66, 67) may count for this one, and
            // the cost and form fields start at 0. The rest of a REP string instruction keeps the prefixes
            // and sizes its first call decoded.
            ulong fields = defaultSize == 4 ? CpuState8086.PrefixFields32 : CpuState8086.PrefixFields16;
            s.PrefixFields = continuing ? s.PrefixFields & CpuState8086.PrefixFieldsKept : fields;
            // Among them the class of the fault being delivered, or a fault left half-delivered by an
            // earlier instruction would turn this one's first fault into a #DF (Table 6-5).
            s.ProgressFields = 0;
            s.RepeatCount = 0;
            return defaultSize;
        }

        // Runs the handler of the opcode.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Dispatch(ref CpuState8086 s, byte b)
        {
            // Dispatch. A mid-instruction CPU fault (e.g. a word operand that
            // straddles the 64 KB segment limit on the 80286+) unwinds via
            // Cpu8086FaultException so the partially-decoded instruction is
            // abandoned BEFORE it mutates any register or memory; we then
            // restore the instruction-start IP (faults save the faulting
            // instruction's address, not the next one) and deliver the fault.
            // LOCK-prefix validity (80286+). A LOCK on anything outside the
            // documented lockable read-modify-write-to-memory set raises #UD
            // before the instruction executes; checked centrally so the whole
            // opcode space is covered (the ModR/M peek happens only on the rare
            // locked-instruction path).
            if (s.LockPrefix && s.LockUdChecks && !Insn.LockIsLegal(ref s, b))
            {
                Insn.RaiseInvalidOpcode(ref s);
            }
            else
            {
                _table.Primary[b](ref s);
            }
        }

        // The end of an instruction, finished or faulted: counts it, works out its clocks, and returns them.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int FinishInstruction(ref CpuState8086 s, byte b, int prefixes, bool continuing)
        {
            // A REP string instruction that stopped between repetitions is not retired yet.
            if (!s.RepPaused)
            {
                s.TotalInstructionsExecuted++;
            }

            // ── Cycle cost, applied CENTRALLY here, NOT in the handlers ──
            // The handler's cost for the decoded operand form (s.MemoryOperand: a memory operand
            // was decoded; the reg-vs-mem DIRECTION is fixed by the opcode byte), plus the
            // effective-address cost for a memory operand, plus the segment-override cost.
            // All of it for the opcode and the reg field stands in one entry of DispatchTable.Clocks; only a
            // repeated string instruction is worked out from its repetitions.
            bool memoryOperand = s.MemoryOperand;
            DispatchTable table = s.DispatchTable!;
            int opcode = b == 0x0F ? DispatchTable.TwoByteOpcodes + s.CurrentOpcode : b;
            ref readonly CycleTiming.InstructionClocks clocks = ref table.Clocks[(opcode << 3) | s.ModRmReg];
            int cycles = s.Cycles;
            if (s.RepPrefix != 0 || continuing) cycles += InstructionCost(ref s, table, b, continuing);
            else if (s.BranchTaken != 0) cycles += clocks.Taken;
            else cycles += memoryOperand ? clocks.Memory : clocks.Register;
            if (continuing && !s.FaultRaisedThisInstruction)
            {
                // The rest of a REP string instruction: no address, prefix or fetch cost, the
                // instruction was decoded and fetched by its first call. Back on the first
                // prefix byte again if it still is not done.
                if (s.RepPaused)
                {
                    s.RepEndEip = s.EIP;
                    s.EIP = s.InstructionStartEip;
                    s.RepContinuing = true;
                }
                s.Cycles = cycles;
                int partCycles = cycles > 0 ? cycles : 0;
                if (s.MemoryClock != null) partCycles += s.MemoryClock.TakeWaits();
                // Only the part that finishes the string counts as a retired instruction.
                if (s.RepPaused) AccountCycles(partCycles);
                else AccountInstruction(partCycles);
                return partCycles;
            }
            if (memoryOperand)
            {
                cycles += s.EaCycles;
            }
            if (s.SegmentOverride >= 0)
            {
                cycles += table.OverrideCost;
            }

            // Cheap prefetch / instruction-fetch correction (the "floor"),
            // applied to EVERY executed instruction (mapped or not):
            // base + codeBytes * perByte, computed ONCE here from the IP delta —
            // no per-byte hot-path work. A control-transfer instruction
            // redirects IP, so (IP - start) is NOT its length; clamp out-of-
            // range deltas to a representative length so a taken branch doesn't
            // get a nonsense fetch cost. Approximation only (no BIU) — see
            // docs/cycle-timing-good-enough.md.
            // None from the 80286 on (CycleTables.PrefetchBaseFor).
            if (table.HasFetchCost)
            {
                int codeBytes = (int)((s.EIP - s.InstructionStartEip) & (CpuState8086.EipMask16 | s.EipMaskHigh));
                if (codeBytes < 1 || codeBytes > 10)
                {
                    codeBytes = 3;   // IP redirected (branch/return/INT) — typical fetched length
                }
                cycles += table.PrefetchBase + codeBytes * table.PrefetchPerByte;
            }
            if (table.HasExtraClocks)
            {
                if (b == 0x0F) prefixes++;   // it takes a clock to decode, as a prefix does (ExtraClocks486.Add)
                cycles = CycleTiming.ExtraClocks486.Add(ref s, clocks.Use, prefixes, cycles);
            }
            s.Cycles = cycles;

            // A REP string instruction that stopped between repetitions (CpuState8086.RepPaused):
            // EIP goes back on its first prefix byte, so the next boundary takes a pending
            // interrupt with that address pushed (the handler's IRET comes back to the string),
            // or goes on with the next repetition. Done after the fetch cost above, which
            // measures the instruction's length from EIP.
            if (s.RepPaused)
            {
                s.RepEndEip = s.EIP;
                s.EIP = s.InstructionStartEip;
                s.RepContinuing = true;
            }

            if (cycles <= 0) cycles = DefaultCycles;
            if (s.MemoryClock != null) cycles += s.MemoryClock.TakeWaits();
            // A REP string instruction stopped between repetitions is not retired yet: its
            // cycles count, the instruction counts once, in the call that finishes it.
            if (s.RepPaused) AccountCycles(cycles);
            else AccountInstruction(cycles);
            return cycles;
        }

        // Takes a pending NMI or interrupt, or lets a halted processor idle for one step. True when
        // this step is used up; false when the next instruction runs. A method of its own, as few
        // steps come here.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TakeInterruptOrIdle(ref CpuState8086 s, bool holdOff)
        {
            if (s.NmiPending && !holdOff)
            {
                s.NmiPending = false;
                s.Halted = false;
                // A REP string instruction stopped between repetitions is started again from
                // its first byte after the handler (CpuState8086.RepContinuing).
                s.RepContinuing = false;
                s.DeliveringFaultClass = CpuState8086.FaultClassNone;
                DeliverExternal(ref s, 2);
                CycleTiming.ExtraClocks486.StartAfresh(ref s);
                return true;
            }
            if (s.IntrPending && s.IF && !holdOff)
            {
                s.Halted = false;
                s.RepContinuing = false;
                s.DeliveringFaultClass = CpuState8086.FaultClassNone;
                byte vector = OnInterruptAcknowledge != null ? OnInterruptAcknowledge() : (byte)0xFF;
                DeliverExternal(ref s, vector);
                CycleTiming.ExtraClocks486.StartAfresh(ref s);
                return true;
            }

            // A halted CPU (HLT) idles until an interrupt wakes it (serviced
            // above); meanwhile it retires no instruction and fetches nothing.
            return s.Halted;
        }

        // Prefix loop — consume bytes until a non-prefix opcode arrives.
        // Recognises every legacy x86 prefix family:
        //   - Segment overrides 0x26 / 0x2E / 0x36 / 0x3E (ES/CS/SS/DS).
        //   - FS / GS overrides 0x64 / 0x65 (80386+; harmless on earlier
        //     silicon because real code never emits them).
        //   - Operand-size 0x66, Address-size 0x67 (80386+): the prefix
        //     selects the size that is NOT the code segment's default.
        //     Its effect depends only on whether it is present, never on
        //     how many times it appears: 67 67 in a 16-bit segment is a
        //     32-bit address, not a 16-bit one. 80386 Programmer's
        //     Reference Manual section 16.2 ("These prefixes reverse the
        //     default size selected by the D-bit") and Table 17-1
        //     "Effective Size Attributes", which lists only prefix
        //     present Y or N. Windows 3.1 VGA.DRV segment 2 offset 1B4D
        //     carries 67 67 2E FF A2 (jmp cs:[edx+...]); counting the
        //     prefixes as a toggle made it [bp+si+...] and a #GP.
        //   - REP / REPE / REPNE 0xF2 / 0xF3, LOCK 0xF0.
        // Each byte goes into CpuState8086.FirstOpcode as it is read: when the fetch after it faults, the
        // cost of the step is looked up by the last byte that came.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte FetchOpcode(ref CpuState8086 s, byte defaultSize)
        {
            while (true)
            {
                byte opcode = MemoryAccess.FetchInstruction(ref s);
                s.FirstOpcode = opcode;
                s.EIP = (s.EIP + 1u) & (CpuState8086.EipMask16 | s.EipMaskHigh);   // wrap per code-segment size (16 or 32-bit)

                switch (opcode)
                {
                    case 0x26: s.SegmentOverride = 0; continue; // ES:
                    case 0x2E: s.SegmentOverride = 1; continue; // CS:
                    case 0x36: s.SegmentOverride = 2; continue; // SS:
                    case 0x3E: s.SegmentOverride = 3; continue; // DS:
                    case 0x64:
                        // FS: override — 80386+ only. On 8086/8088/80186/80286,
                        // 0x64 is an UNDEFINED opcode (no prefix meaning). Fall
                        // through to dispatch where Primary[0x64] is OpInvalid.
                        // RCA 2026-05-18: Wave 4.5a accepted these prefixes
                        // unconditionally; SST/8088 caught the regression on
                        // opcode group "64" (1/200 pass) because the byte was
                        // swallowed as a prefix instead of raising as invalid.
                        if (_level >= CpuLevel.Intel80386) { s.SegmentOverride = 4; continue; }
                        break;
                    case 0x65:
                        // GS: override — 80386+ only (see 0x64 RCA above).
                        if (_level >= CpuLevel.Intel80386) { s.SegmentOverride = 5; continue; }
                        break;
                    case 0x66:
                        // Operand-size override — 80386+ only. On lower CPUs
                        // 0x66 is undefined. Sets the non-default size; a
                        // second 66 changes nothing (see the loop comment).
                        if (_level >= CpuLevel.Intel80386)
                        {
                            s.OperandSize = (byte)(defaultSize == 2 ? 4 : 2);
                            continue;
                        }
                        break;
                    case 0x67:
                        // Address-size override — 80386+ only (see 0x66 RCA above).
                        if (_level >= CpuLevel.Intel80386)
                        {
                            s.AddressSize = (byte)(defaultSize == 2 ? 4 : 2);
                            continue;
                        }
                        break;
                    case 0xF0: s.LockPrefix = true;   continue; // LOCK
                    case 0xF2: s.RepPrefix = 0xF2;    continue; // REPNE
                    case 0xF3: s.RepPrefix = 0xF3;    continue; // REP / REPE
                    default: break;
                }
                return opcode;
            }
        }

        // Tells the tracer about the whole instruction, at its opcode after the prefixes. The size and
        // the flags of an instruction are not known here, so they are 0 and None. When the fetch of
        // the opcode faulted there was no instruction, and the event is empty.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Trace(uint startLinear, byte opcode, bool opcodeFetched, CpuTraceStage stage)
        {
            CpuTraceEvent evt = opcodeFetched ? new CpuTraceEvent(startLinear, opcode, 0, InstructionFlags.None, this) : default;
            TraceInstruction(in evt, stage);
        }

        // An instruction that faulted: everything goes back to where it began, and the fault is
        // delivered.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AbandonInstruction(ref CpuState8086 s, Cpu8086FaultException fault)
        {
            s.EIP = s.InstructionStartEip;   // fault rewind: full 32-bit start address
            MemoryAccess.DropFetchBlock(ref s);
            // The stack pointer goes back too (see InstructionStartEsp). An instruction
            // that switched SS before it faulted (a call gate or an INT to an inner ring
            // whose push to the NEW stack faults) has already put SS back itself, before
            // the fault reached here (Translation.SegmentLoader.RestoreStack, called from
            // the interrupt and call-gate paths; 80386 Programmer's Reference Manual
            // §9.1), so the old ESP pairs with the old SS. Until 2026-11-08 the new SS was
            // kept here - BUGS.md "Intel x86, a fault after a stack switch keeps the new SS".
            s.ESP = s.InstructionStartEsp;
            // The other general registers and the flags go back too, to where the
            // instruction (or the current REP repetition) began, before the fault pushes
            // FLAGS (CpuState8086.RestartEax; i486 PRM 1992, section 9.2).
            CpuState8086.RestoreRestartState(ref s);
            Insn.RaiseFault(ref s, fault.Vector, fault.ErrorCode, fault.HasErrorCode);
        }

        // ── Single-step trap (interrupt 1) ──────────────────────────────
        // i486 PRM 1992, section 11.3.1.4 (486prm.txt lines 12840-12868): the trap occurs
        // after an instruction is executed if TF was set before it; the processor clears TF
        // before calling the handler (the interrupt entry does that); it is taken before an
        // external interrupt that arrives at the same time, which holds here because this
        // runs at the end of the instruction and the interrupt check runs at the start of
        // the next one. Stepping an INT n traps with the handler's first instruction as the
        // return address (lines 12866-12868), which is what delivering it after the INT
        // gives. Section 9.9.1: interrupt 1, a trap, no error code; DR6 bit BS (bit 14)
        // tells the handler it was a single step (section 11.2.3, Table 11-2).
        // Not after an instruction that faulted: the fault is delivered instead and the
        // instruction has not been executed. Not after MOV SS or POP SS: "the Intel486
        // processor inhibits interrupts, debug exceptions, and single-step trap exceptions
        // after either a MOV to SS instruction or a POP to SS instruction, until the
        // instruction boundary following the next instruction" (section 9.3, lines
        // 10087-10090), so the trap comes after the instruction that follows, when TF is
        // still set. STI holds off interrupts only, not this trap.
        // Not after a REP string instruction that stopped between two repetitions
        // (CpuState8086.RepPaused): the instruction is not finished, and the trap comes
        // when it is. The 80386 PRM's single-step section (386INTEL.PT1 lines 10367-10374)
        // speaks of the end of an instruction only and says nothing about repetitions;
        // this keeps the trap after the whole instruction, as before 2026-11-20.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DeliverSingleStep(ref CpuState8086 s, byte opcode)
        {
            bool ssLoad = opcode == 0x17 || (opcode == 0x8E && s.ModRmReg == 2);
            if (!ssLoad)
            {
                s.DR6 |= DebugStatusSingleStep;
                s.DeliveringFaultClass = CpuState8086.FaultClassNone;
                DeliverTrap(ref s, 1);
            }
        }

        // The instruction's cost from its handler's cycle label for this CPU, read into flat
        // arrays when the CPU was created (DispatchTable.CostReg and friends, built by
        // CycleTiming.CycleLabels). A 0x0F two-byte opcode is costed by its second byte (the
        // escape handler put it in CurrentOpcode); a group opcode (0x80-0x83, the shifts,
        // 0xF6, 0xF7, 0xFE, 0xFF, and 0F 00 / 0F 01 / 0F BA) by its ModR/M reg field. An
        // instruction without a label costs CycleLabels.FallbackCycles, already in the arrays.
        // Only instructions with a repeat prefix come here; for the others the same choice was made once,
        // when DispatchTable.Clocks was built.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int InstructionCost(ref CpuState8086 s, DispatchTable table, byte opcode, bool continuing)
        {
            bool memoryOperand = s.MemoryOperand;
            if (opcode == 0x0F)
            {
                int second = s.CurrentOpcode & 0xFF;
                if (table.SecondaryIsGroup[second])
                {
                    int index = (second << 3) | s.ModRmReg;
                    return memoryOperand ? table.SecondaryGroupCostMem[index] : table.SecondaryGroupCostReg[index];
                }
                else
                {
                    // A taken 0F 80-8F Jcc costs its taken count (CpuState8086.BranchTaken).
                    return s.BranchTaken != 0
                        ? table.SecondaryCostTaken[second]
                        : memoryOperand ? table.SecondaryCostMem[second] : table.SecondaryCostReg[second];
                }
            }
            else if (table.IsGroup[opcode])
            {
                int index = (opcode << 3) | s.ModRmReg;
                return memoryOperand ? table.GroupCostMem[index] : table.GroupCostReg[index];
            }
            else if (s.RepPrefix != 0 && table.RepeatStart[opcode] >= 0)
            {
                // A REP-prefixed string instruction: the start cost plus the cost of each
                // repetition it did (CpuState8086.RepeatCount), as the manuals print it. A
                // string done in several calls (CpuState8086.RepPaused) pays the start cost in
                // its first call and the repetitions in each, so the sum is the manual's
                // figure; the 80486's own figures for a count of 0 or 1 apply only to a
                // string that ends in its first call.
                return continuing
                    ? RepeatOnlyCost(table, opcode, s.RepeatCount)
                    : s.RepPaused
                        ? RepeatStartedCost(table, opcode, s.RepeatCount)
                        : RepeatCost(table, opcode, s.RepeatCount);
            }
            else if (continuing)
            {
                // A REP string instruction without a REP label for this CPU (the 8086, 8088
                // and 80186 labels give the plain form only) is charged its plain cost once,
                // in its first call, as it was before the string was split.
                return 0;
            }
            else
            {
                // A taken Jcc, JCXZ, LOOP, LOOPE, LOOPNE or INTO costs its taken count
                // (CpuState8086.BranchTaken, set by the handler).
                return s.BranchTaken != 0
                    ? table.CostTaken[opcode]
                    : memoryOperand ? table.CostMem[opcode] : table.CostReg[opcode];
            }
        }

        /// <summary>
        /// The cost of a REP-prefixed string instruction that did <paramref name="count"/>
        /// repetitions.
        /// </summary>
        /// <remarks>
        /// The manuals print it as a start cost plus a cost per repetition ("5+4*CX" for REP MOVS
        /// on the 80286); the 80486 also gives its own figure for a count of 0 and, for REP MOVS,
        /// of 1 (i486 PRM 1992, Appendix E, page E-10). A cost too large for an int (a count of
        /// hundreds of millions) is held at int.MaxValue.
        /// </remarks>
        /// <param name="table">
        /// The dispatch table with the REP cost arrays.
        /// </param>
        /// <param name="opcode">
        /// The primary opcode.
        /// </param>
        /// <param name="count">
        /// The repetitions done.
        /// </param>
        /// <returns>
        /// The clock cycles.
        /// </returns>
        private static int RepeatCost(DispatchTable table, int opcode, uint count)
        {
            if (count == 0)
            {
                return table.RepeatNone[opcode];
            }
            if (count == 1)
            {
                return table.RepeatOnce[opcode];
            }
            return RepeatStartedCost(table, opcode, count);
        }

        /// <summary>
        /// The cost of the first call of a REP-prefixed string instruction that stopped after
        /// <paramref name="count"/> repetitions with more to do (CpuState8086.RepPaused): the
        /// start cost plus the repetitions. Never the 80486's own figures for a count of 0 or
        /// 1, which are for a whole string of that length.
        /// </summary>
        /// <param name="table">The dispatch table with the REP cost arrays.</param>
        /// <param name="opcode">The primary opcode.</param>
        /// <param name="count">The repetitions done in this call.</param>
        /// <returns>The clock cycles.</returns>
        private static int RepeatStartedCost(DispatchTable table, int opcode, uint count)
        {
            long cost = table.RepeatStart[opcode] + (long)count * table.RepeatPer[opcode];
            return cost > int.MaxValue ? int.MaxValue : (int)cost;
        }

        /// <summary>
        /// The cost of a later call of a REP-prefixed string instruction that an earlier call
        /// stopped between repetitions (CpuState8086.RepContinuing): the repetitions only; the
        /// first call paid the start cost.
        /// </summary>
        /// <param name="table">The dispatch table with the REP cost arrays.</param>
        /// <param name="opcode">The primary opcode.</param>
        /// <param name="count">The repetitions done in this call.</param>
        /// <returns>The clock cycles.</returns>
        private static int RepeatOnlyCost(DispatchTable table, int opcode, uint count)
        {
            long cost = (long)count * table.RepeatPer[opcode];
            return cost > int.MaxValue ? int.MaxValue : (int)cost;
        }

        /// <summary>
        /// Fallback cycle count returned for an opcode whose handler has not yet
        /// been wired to the "good-enough" timing tables. Kept at 1 so the
        /// returned value matches the pre-timing scaffold behaviour exactly
        /// during the incremental handler rollout; replaced by the real
        /// per-instruction total once a handler calls
        /// <see cref="CycleTiming.Timing"/>.
        /// </summary>
        private const int DefaultCycles = 1;

        /// <summary>
        /// DR6 bit 14, BS: the debug exception was a single-step trap (i486 PRM 1992,
        /// section 11.2.3 and Table 11-2).
        /// </summary>
        private const uint DebugStatusSingleStep = 1u << 14;


        /// <summary>
        /// Report a call or return that has just run (cold: only with a call-stack tracker).
        /// <paramref name="op"/> is the opcode byte after the prefixes. A call is CALL near or far
        /// (E8, 9A, FF /2, FF /3), INT3, INT n or INTO; a return is RET, RETF or IRET. The stack
        /// slot is the LINEAR address of SS:ESP (SS:SP with a 16-bit stack), so slots compare
        /// across the whole stack.
        /// </summary>
        private void ReportCall(ICallStackTracker callStack, byte op, uint callerLinear, bool code32)
        {
            if (_level < CpuLevel.Intel80186)
            {
                // 8086 / 8088: C0 / C1 / C8 / C9 repeat C2 / C3 / CA / CB.
                if (op == 0xC0 || op == 0xC1 || op == 0xC8 || op == 0xC9) op = (byte)(op + 2);
            }
            bool isCall;
            switch (op)
            {
                case 0xE8: case 0x9A: case 0xCC: case 0xCD: case 0xCE: case 0xFF:
                    isCall = true;
                    break;
                case 0xC2: case 0xC3: case 0xCA: case 0xCB: case 0xCF:
                    isCall = false;
                    break;
                default:
                    return;
            }

            ref CpuState8086 s = ref _regs.State;
            bool stack32 = s.Pmode && _level >= CpuLevel.Intel80386 && ((s.SsAccess >> 8) & 0x04) != 0;
            uint sp = stack32 ? s.ESP : (s.ESP & 0xFFFFu);
            uint ssBase = s.Pmode ? s.SsBase : ((uint)s.SS << 4);
            uint slot = ssBase + sp;
            uint now = BreakpointAddress;
            if (!isCall)
            {
                callStack.OnReturnFromStack(now, slot);
                return;
            }

            // The length (for the return address) and, for FF, whether it is a call at all, from
            // the bytes of the instruction (read without any effect on the machine). The code
            // size is the one the instruction ran with: a far call may have changed CS since.
            DecodedInstruction8086 d = Cpu8086Decoder.Decode(
                new CodeBytes(Bus, _protectedSegmenter), callerLinear, code32, _level >= CpuLevel.Intel80186);
            if (op == 0xFF && d.Mnemonic != Mnemonic8086.Call && d.Mnemonic != Mnemonic8086.CallFar) return;
            uint returnLinear = callerLinear + d.Length;
            if (now == returnLinear) return;   // INTO that did not trap
            callStack.OnCallOnStack(callerPc: callerLinear, targetPc: now, returnPc: returnLinear, returnSlot: slot);
        }

        /// <summary>
        /// Retire up to <paramref name="count"/> instructions in a tight
        /// loop. Equivalent to calling <see cref="ExecuteOne"/> in a loop;
        /// kept as a separate method so the JIT can specialise the inner
        /// loop without the call-site overhead of a managed delegate.
        /// </summary>
        /// <param name="count">Maximum number of instructions to retire.</param>
        /// <returns>Total cycles consumed across the retired instructions.</returns>
        public long ExecuteMany(int count)
        {
            long total = 0;
            for (int i = 0; i < count; i++)
            {
                total += ExecuteOne();
                if (StopMode != StopMode.NONE)
                {
                    break;
                }
            }
            return total;
        }
    }
}
