//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Intel 8086 / 8088 CPU Registers — <b>dual surface</b>. The hot path
    /// stores all register and flag state in a public <see cref="State"/>
    /// field of <see cref="CpuState8086"/> (mutable struct, public fields,
    /// zero accessor overhead). The debugger / UI / register-info reflection
    /// surface is the <c>[Register]</c>-decorated properties on this class,
    /// which are thin pass-throughs that read and write the struct fields
    /// directly.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Which surface to use:</b> instruction handlers that matter for
    /// throughput read <c>_regs.State.AX</c>, <c>_regs.State.CF</c> directly;
    /// external callers (the debugger, tests that want named access, trace
    /// formatters) use the properties <c>_regs.AX</c>, <c>_regs.CF</c>. Both
    /// surfaces reflect the same underlying state.
    /// </para>
    /// </remarks>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("General", "== General Purpose Registers ==", 2)]
    [RegisterGroup("8bit", "== 8-bit Register Access ==", 3)]
    [RegisterGroup("Index", "== Index and Pointer Registers ==", 4)]
    [RegisterGroup("Segment", "== Segment Registers ==", 5)]
    [RegisterGroup("Status", "== CPU Status and Flags ==", 6)]
    [RegisterGroup("Extended", "== 32-bit Extended Registers (80386+) ==", 7)]
    public class Intel8086Registers : RegistersBase
    {
        /// <summary>
        /// Hot-path state — <b>public mutable struct</b>, public fields.
        /// Instruction handlers on the hot path read/write this directly
        /// (e.g., <c>_regs.State.AX = (ushort)(_regs.State.AX + _regs.State.BX)</c>)
        /// to avoid property-accessor overhead. Declared as a field (not a
        /// property) so that <c>_regs.State.AX = value</c> mutates in place —
        /// a property getter would return a copy.
        /// </summary>
        public CpuState8086 State;

        private readonly CpuLevel _cpuLevel;

        /// <summary>Construct registers defaulting to the Intel 8086 silicon variant.</summary>
        public Intel8086Registers() : this(CpuLevel.Intel8086) { }

        /// <summary>Construct registers for a specific silicon variant — 8086 and 8088 are software-identical, so the variant is recorded but does not alter behaviour.</summary>
        /// <param name="cpuLevel">Which silicon variant these registers belong to.</param>
        public Intel8086Registers(CpuLevel cpuLevel)
        {
            _cpuLevel = cpuLevel;
            ResetRegs();
        }

        /// <summary>Silicon variant — set at construction time and immutable for the lifetime of this register file.</summary>
        public CpuLevel Variant => _cpuLevel;

        // ── 16-bit general-purpose registers ────────────────────────────

        /// <summary>AX — primary accumulator. Wraps <see cref="CpuState8086.AX"/>.</summary>
        [Register("AX", Group = "General", DisplayOrder = 0, Description = "Primary Accumulator Register", ShowInTrace = true, TraceOrder = 1)]
        public ushort AX { get => State.AX; set => State.AX = value; }

        /// <summary>BX — base register, also a memory-address base.</summary>
        [Register("BX", Group = "General", DisplayOrder = 1, Description = "Base Register", ShowInTrace = true, TraceOrder = 2)]
        public ushort BX { get => State.BX; set => State.BX = value; }

        /// <summary>CX — count register, implicit counter for LOOP / REP / shifts (CL).</summary>
        [Register("CX", Group = "General", DisplayOrder = 2, Description = "Count Register", ShowInTrace = true, TraceOrder = 3)]
        public ushort CX { get => State.CX; set => State.CX = value; }

        /// <summary>DX — data register, holds the I/O port for IN/OUT and the high half of MUL/DIV.</summary>
        [Register("DX", Group = "General", DisplayOrder = 3, Description = "Data Register", ShowInTrace = true, TraceOrder = 4)]
        public ushort DX { get => State.DX; set => State.DX = value; }

        // ── 8-bit halves ────────────────────────────────────────────────

        /// <summary>AL — low byte of AX.</summary>
        [Register("AL", Group = "8bit", DisplayOrder = 0, Description = "Accumulator Low")]
        public byte AL
        {
            get => (byte)(State.AX & 0xFF);
            set => State.AX = (ushort)((State.AX & 0xFF00) | value);
        }

        /// <summary>AH — high byte of AX.</summary>
        [Register("AH", Group = "8bit", DisplayOrder = 1, Description = "Accumulator High")]
        public byte AH
        {
            get => (byte)(State.AX >> 8);
            set => State.AX = (ushort)((State.AX & 0x00FF) | (value << 8));
        }

        /// <summary>BL — low byte of BX.</summary>
        [Register("BL", Group = "8bit", DisplayOrder = 2, Description = "Base Low")]
        public byte BL
        {
            get => (byte)(State.BX & 0xFF);
            set => State.BX = (ushort)((State.BX & 0xFF00) | value);
        }

        /// <summary>BH — high byte of BX.</summary>
        [Register("BH", Group = "8bit", DisplayOrder = 3, Description = "Base High")]
        public byte BH
        {
            get => (byte)(State.BX >> 8);
            set => State.BX = (ushort)((State.BX & 0x00FF) | (value << 8));
        }

        /// <summary>CL — low byte of CX (implicit shift counter).</summary>
        [Register("CL", Group = "8bit", DisplayOrder = 4, Description = "Count Low")]
        public byte CL
        {
            get => (byte)(State.CX & 0xFF);
            set => State.CX = (ushort)((State.CX & 0xFF00) | value);
        }

        /// <summary>CH — high byte of CX.</summary>
        [Register("CH", Group = "8bit", DisplayOrder = 5, Description = "Count High")]
        public byte CH
        {
            get => (byte)(State.CX >> 8);
            set => State.CX = (ushort)((State.CX & 0x00FF) | (value << 8));
        }

        /// <summary>DL — low byte of DX.</summary>
        [Register("DL", Group = "8bit", DisplayOrder = 6, Description = "Data Low")]
        public byte DL
        {
            get => (byte)(State.DX & 0xFF);
            set => State.DX = (ushort)((State.DX & 0xFF00) | value);
        }

        /// <summary>DH — high byte of DX.</summary>
        [Register("DH", Group = "8bit", DisplayOrder = 7, Description = "Data High")]
        public byte DH
        {
            get => (byte)(State.DX >> 8);
            set => State.DX = (ushort)((State.DX & 0x00FF) | (value << 8));
        }

        // ── Index / pointer registers ───────────────────────────────────

        /// <summary>SI — Source Index.</summary>
        [Register("SI", Group = "Index", DisplayOrder = 0, Description = "Source Index", ShowInTrace = true, TraceOrder = 5)]
        public ushort SI { get => State.SI; set => State.SI = value; }

        /// <summary>DI — Destination Index.</summary>
        [Register("DI", Group = "Index", DisplayOrder = 1, Description = "Destination Index", ShowInTrace = true, TraceOrder = 6)]
        public ushort DI { get => State.DI; set => State.DI = value; }

        /// <summary>BP — Base Pointer (default segment SS).</summary>
        [Register("BP", Group = "Index", DisplayOrder = 2, Description = "Base Pointer", ShowInTrace = true, TraceOrder = 7)]
        public ushort BP { get => State.BP; set => State.BP = value; }

        /// <summary>SP — Stack Pointer.</summary>
        [Register("SP", Group = "Index", DisplayOrder = 3, Description = "Stack Pointer", ShowInTrace = true, TraceOrder = 8)]
        public ushort SP { get => State.SP; set => State.SP = value; }

        // ── Segment registers ───────────────────────────────────────────

        // Phase C-5 design note (2026-05-18): segment property setters
        // remain direct writes (no SegmentLoader route). Rationale:
        // ─ Real-mode tests pin InterruptInhibit semantics on the SS
        //   write only when it comes from MOV SS / POP SS opcode dispatch
        //   (Op8E_MovSregRm16_LoadsDs explicitly asserts a DS load doesn't
        //   set the inhibit; routing the property setter through
        //   SegmentLoader would also trip the SS-priming latch from test
        //   scaffolding).
        // ─ The shadow descriptor on PE=0 doesn't affect memory accesses
        //   (the flat-bus shortcut in MemoryAccess uses `selector << 4`
        //   directly), so stale shadows are harmless in real mode.
        // ─ Tests that enable protected mode mid-execution must re-prime
        //   the shadow through SegmentLoader (mirroring silicon: the
        //   first thing real OS code does after setting CR0.PE is a far
        //   JMP that reloads CS with its protected-mode descriptor).

        /// <summary>CS — Code Segment.</summary>
        [Register("CS", Group = "Segment", DisplayOrder = 0, Description = "Code Segment", ShowInTrace = true, TraceOrder = 9)]
        public ushort CS { get => State.CS; set => State.CS = value; }

        /// <summary>DS — Data Segment.</summary>
        [Register("DS", Group = "Segment", DisplayOrder = 1, Description = "Data Segment", ShowInTrace = true, TraceOrder = 10)]
        public ushort DS { get => State.DS; set => State.DS = value; }

        /// <summary>ES — Extra Segment.</summary>
        [Register("ES", Group = "Segment", DisplayOrder = 2, Description = "Extra Segment", ShowInTrace = true, TraceOrder = 11)]
        public ushort ES { get => State.ES; set => State.ES = value; }

        /// <summary>SS — Stack Segment.</summary>
        [Register("SS", Group = "Segment", DisplayOrder = 3, Description = "Stack Segment", ShowInTrace = true, TraceOrder = 12)]
        public ushort SS { get => State.SS; set => State.SS = value; }

        /// <summary>FS — additional segment register (80386+); often used for thread-local storage.</summary>
        [Register("FS", Group = "Segment", DisplayOrder = 4, Description = "Extra Segment FS (80386+)")]
        public ushort FS { get => State.FS; set => State.FS = value; }

        /// <summary>GS — additional segment register (80386+); often used for system data structures.</summary>
        [Register("GS", Group = "Segment", DisplayOrder = 5, Description = "Extra Segment GS (80386+)")]
        public ushort GS { get => State.GS; set => State.GS = value; }

        // ── 32-bit extended registers (80386+) ──────────────────────────
        // These properties share storage with the 16-bit fields above via
        // LayoutKind.Explicit on CpuState8086 — writing EAX updates the low
        // 16 bits visible as AX, and writing AX leaves the upper 16 of EAX
        // intact (exactly matching real x86 silicon semantics).

        /// <summary>EAX — 32-bit extended accumulator (80386+).</summary>
        [Register("EAX", Group = "Extended", DisplayOrder = 0, Description = "Extended Accumulator (80386+)", BitWidth = 32)]
        public uint EAX { get => State.EAX; set => State.EAX = value; }

        /// <summary>EBX — 32-bit extended base register (80386+).</summary>
        [Register("EBX", Group = "Extended", DisplayOrder = 1, Description = "Extended Base Register (80386+)", BitWidth = 32)]
        public uint EBX { get => State.EBX; set => State.EBX = value; }

        /// <summary>ECX — 32-bit extended count register (80386+).</summary>
        [Register("ECX", Group = "Extended", DisplayOrder = 2, Description = "Extended Count Register (80386+)", BitWidth = 32)]
        public uint ECX { get => State.ECX; set => State.ECX = value; }

        /// <summary>EDX — 32-bit extended data register (80386+).</summary>
        [Register("EDX", Group = "Extended", DisplayOrder = 3, Description = "Extended Data Register (80386+)", BitWidth = 32)]
        public uint EDX { get => State.EDX; set => State.EDX = value; }

        /// <summary>ESI — 32-bit extended source index (80386+).</summary>
        [Register("ESI", Group = "Extended", DisplayOrder = 4, Description = "Extended Source Index (80386+)", BitWidth = 32)]
        public uint ESI { get => State.ESI; set => State.ESI = value; }

        /// <summary>EDI — 32-bit extended destination index (80386+).</summary>
        [Register("EDI", Group = "Extended", DisplayOrder = 5, Description = "Extended Destination Index (80386+)", BitWidth = 32)]
        public uint EDI { get => State.EDI; set => State.EDI = value; }

        /// <summary>EBP — 32-bit extended base pointer (80386+).</summary>
        [Register("EBP", Group = "Extended", DisplayOrder = 6, Description = "Extended Base Pointer (80386+)", BitWidth = 32)]
        public uint EBP { get => State.EBP; set => State.EBP = value; }

        /// <summary>ESP — 32-bit extended stack pointer (80386+).</summary>
        [Register("ESP", Group = "Extended", DisplayOrder = 7, Description = "Extended Stack Pointer (80386+)", BitWidth = 32)]
        public uint ESP { get => State.ESP; set => State.ESP = value; }

        /// <summary>
        /// EIP — 32-bit extended instruction pointer (80386+). On 8086 / 80186
        /// / 80286 only the low 16 bits are meaningful (mirrored by
        /// <see cref="IP"/>); on 80386+ in 32-bit modes the full dword is
        /// used and <see cref="PC"/> still resolves to the same storage.
        /// </summary>
        [Register("EIP", Group = "Extended", DisplayOrder = 8, Description = "Extended Instruction Pointer (80386+)", BitWidth = 32)]
        public uint EIP
        {
            get => State.EIP;
            set
            {
                State.EIP = value;
                MemoryAccess.DropFetchBlock(ref State);
            }
        }

        /// <summary>
        /// EFLAGS — 32-bit extended FLAGS register (80386+). Holds the
        /// 80286+ system flags (IOPL, NT) and the 80386+ flags (RF, VM,
        /// and on 80486+ AC). The individual bool / typed fields on
        /// <see cref="CpuState8086"/> are the canonical source; this property
        /// derives the full image via <see cref="FlagCompute.PackEFlags"/> on
        /// read and writes it back through <see cref="FlagCompute.UnpackEFlags"/>
        /// so the debugger surface always reflects the live IOPL/NT/VM/RF/AC.
        /// </summary>
        [Register("EFLAGS", Group = "Extended", DisplayOrder = 9, Description = "Extended FLAGS Register (80386+)", BitWidth = 32)]
        public uint EFLAGS
        {
            get => FlagCompute.PackEFlags(ref State);
            set => FlagCompute.UnpackEFlags(ref State, value);
        }

        // ── System registers (80286+ / 80386+), for the debugger ────────
        // Read-only here on purpose: writing CR0, CR3 or a descriptor-table
        // register behind the processor's back would leave its mode and
        // paging state out of step (CR0 changes go through OnCr0Changed).
        // An instruction (MOV CR, LGDT, LLDT, LTR, ...) is the way to change
        // them. Added 2026-11-09: until then the debugger could not read
        // them, so a protected-mode address such as 040F:1A58 could not be
        // turned into a memory address.

        /// <summary>
        /// CR0 — control register 0 (80286 low 16 bits as the MSW; 80386+ full): PE, MP, EM, TS, ET, NE, WP, AM, NW, CD, PG.
        /// </summary>
        [Register("CR0", Group = "System", DisplayOrder = 0, Description = "Control Register 0: PE (bit 0) protected mode, PG (bit 31) paging (80286 MSW / 80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint CR0 => State.CR0;

        /// <summary>
        /// CR2 — the linear address of the last page fault (80386+).
        /// </summary>
        [Register("CR2", Group = "System", DisplayOrder = 1, Description = "Control Register 2: linear address of the last page fault (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint CR2 => State.CR2;

        /// <summary>
        /// CR3 — the physical address of the page directory (80386+).
        /// </summary>
        [Register("CR3", Group = "System", DisplayOrder = 2, Description = "Control Register 3: page directory base (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint CR3 => State.CR3;

        /// <summary>
        /// CR4 — later extensions; the 80386 and the original 80486 do not have it, so it stays 0 there.
        /// </summary>
        [Register("CR4", Group = "System", DisplayOrder = 3, Description = "Control Register 4 (not on the 80386 or the original 80486; 0 there)", BitWidth = 32, IsReadOnly = true)]
        public uint CR4 => State.CR4;

        /// <summary>
        /// GDTR base — the linear address of the global descriptor table (80286+).
        /// </summary>
        [Register("GDTR_BASE", Group = "System", DisplayOrder = 4, Description = "Global Descriptor Table base, linear (80286+)", BitWidth = 32, IsReadOnly = true)]
        public uint GdtrBase => State.GdtrBase;

        /// <summary>
        /// GDTR limit — the last valid byte offset in the global descriptor table (80286+).
        /// </summary>
        [Register("GDTR_LIMIT", Group = "System", DisplayOrder = 5, Description = "Global Descriptor Table limit (80286+)", BitWidth = 16, IsReadOnly = true)]
        public ushort GdtrLimit => State.GdtrLimit;

        /// <summary>
        /// IDTR base — the linear address of the interrupt descriptor table (80286+).
        /// </summary>
        [Register("IDTR_BASE", Group = "System", DisplayOrder = 6, Description = "Interrupt Descriptor Table base, linear (80286+)", BitWidth = 32, IsReadOnly = true)]
        public uint IdtrBase => State.IdtrBase;

        /// <summary>
        /// IDTR limit — the last valid byte offset in the interrupt descriptor table (80286+).
        /// </summary>
        [Register("IDTR_LIMIT", Group = "System", DisplayOrder = 7, Description = "Interrupt Descriptor Table limit (80286+)", BitWidth = 16, IsReadOnly = true)]
        public ushort IdtrLimit => State.IdtrLimit;

        /// <summary>
        /// LDTR — the selector of the current local descriptor table (80286+).
        /// </summary>
        [Register("LDTR", Group = "System", DisplayOrder = 8, Description = "Local Descriptor Table selector (80286+)", BitWidth = 16, IsReadOnly = true)]
        public ushort Ldtr => State.LdtrSelector;

        /// <summary>
        /// LDTR base — the linear address of the current local descriptor table, from its descriptor (80286+).
        /// </summary>
        [Register("LDTR_BASE", Group = "System", DisplayOrder = 9, Description = "Local Descriptor Table base, linear (80286+)", BitWidth = 32, IsReadOnly = true)]
        public uint LdtrBase => State.LdtrBase;

        /// <summary>
        /// LDTR limit — the last valid byte offset in the current local descriptor table (80286+).
        /// </summary>
        [Register("LDTR_LIMIT", Group = "System", DisplayOrder = 10, Description = "Local Descriptor Table limit (80286+)", BitWidth = 32, IsReadOnly = true)]
        public uint LdtrLimit => State.LdtrLimit;

        /// <summary>
        /// TR — the selector of the current task state segment (80286+).
        /// </summary>
        [Register("TR", Group = "System", DisplayOrder = 11, Description = "Task Register: TSS selector (80286+)", BitWidth = 16, IsReadOnly = true)]
        public ushort Tr => State.TrSelector;

        /// <summary>
        /// TR base — the linear address of the current task state segment (80286+).
        /// </summary>
        [Register("TR_BASE", Group = "System", DisplayOrder = 12, Description = "Task State Segment base, linear (80286+)", BitWidth = 32, IsReadOnly = true)]
        public uint TrBase => State.TrBase;

        /// <summary>
        /// TR limit — the last valid byte offset in the current task state segment (80286+).
        /// </summary>
        [Register("TR_LIMIT", Group = "System", DisplayOrder = 13, Description = "Task State Segment limit (80286+)", BitWidth = 32, IsReadOnly = true)]
        public uint TrLimit => State.TrLimit;

        // ── Debug registers (80386+) ────────────────────────────────────

        /// <summary>
        /// DR0 — breakpoint linear address 0 (80386+).
        /// </summary>
        [Register("DR0", Group = "Debug", DisplayOrder = 0, Description = "Debug Register 0: breakpoint address (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint DR0 => State.DR0;

        /// <summary>
        /// DR1 — breakpoint linear address 1 (80386+).
        /// </summary>
        [Register("DR1", Group = "Debug", DisplayOrder = 1, Description = "Debug Register 1: breakpoint address (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint DR1 => State.DR1;

        /// <summary>
        /// DR2 — breakpoint linear address 2 (80386+).
        /// </summary>
        [Register("DR2", Group = "Debug", DisplayOrder = 2, Description = "Debug Register 2: breakpoint address (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint DR2 => State.DR2;

        /// <summary>
        /// DR3 — breakpoint linear address 3 (80386+).
        /// </summary>
        [Register("DR3", Group = "Debug", DisplayOrder = 3, Description = "Debug Register 3: breakpoint address (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint DR3 => State.DR3;

        /// <summary>
        /// DR6 — debug status: which breakpoint or single step fired (80386+).
        /// </summary>
        [Register("DR6", Group = "Debug", DisplayOrder = 4, Description = "Debug Register 6: debug status (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint DR6 => State.DR6;

        /// <summary>
        /// DR7 — debug control: which breakpoints are on, and their kind and length (80386+).
        /// </summary>
        [Register("DR7", Group = "Debug", DisplayOrder = 5, Description = "Debug Register 7: debug control (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint DR7 => State.DR7;

        // ── Hidden part of each segment register ────────────────────────
        // What the last load put in the segment register's hidden part: the
        // linear base, the limit and the access rights. In real and virtual-8086
        // mode the base is the segment value times 16.

        /// <summary>
        /// CS base — the linear address the code segment starts at.
        /// </summary>
        [Register("CS_BASE", Group = "Segment cache", DisplayOrder = 0, Description = "CS hidden base, linear", BitWidth = 32, IsReadOnly = true)]
        public uint CsBase => State.CsBase;

        /// <summary>
        /// CS limit — the last valid offset in the code segment.
        /// </summary>
        [Register("CS_LIMIT", Group = "Segment cache", DisplayOrder = 1, Description = "CS hidden limit", BitWidth = 32, IsReadOnly = true)]
        public uint CsLimit => State.CsLimit;

        /// <summary>
        /// CS access rights — the descriptor's access byte (low) and flags (high), as loaded.
        /// </summary>
        [Register("CS_ACCESS", Group = "Segment cache", DisplayOrder = 2, Description = "CS hidden access rights (access byte, flags)", BitWidth = 16, IsReadOnly = true)]
        public ushort CsAccess => State.CsAccess;

        /// <summary>
        /// DS base — the linear address the data segment starts at.
        /// </summary>
        [Register("DS_BASE", Group = "Segment cache", DisplayOrder = 3, Description = "DS hidden base, linear", BitWidth = 32, IsReadOnly = true)]
        public uint DsBase => State.DsBase;

        /// <summary>
        /// DS limit — the last valid offset in the data segment.
        /// </summary>
        [Register("DS_LIMIT", Group = "Segment cache", DisplayOrder = 4, Description = "DS hidden limit", BitWidth = 32, IsReadOnly = true)]
        public uint DsLimit => State.DsLimit;

        /// <summary>
        /// ES base — the linear address the extra segment starts at.
        /// </summary>
        [Register("ES_BASE", Group = "Segment cache", DisplayOrder = 5, Description = "ES hidden base, linear", BitWidth = 32, IsReadOnly = true)]
        public uint EsBase => State.EsBase;

        /// <summary>
        /// ES limit — the last valid offset in the extra segment.
        /// </summary>
        [Register("ES_LIMIT", Group = "Segment cache", DisplayOrder = 6, Description = "ES hidden limit", BitWidth = 32, IsReadOnly = true)]
        public uint EsLimit => State.EsLimit;

        /// <summary>
        /// SS base — the linear address the stack segment starts at.
        /// </summary>
        [Register("SS_BASE", Group = "Segment cache", DisplayOrder = 7, Description = "SS hidden base, linear", BitWidth = 32, IsReadOnly = true)]
        public uint SsBase => State.SsBase;

        /// <summary>
        /// SS limit — the last valid offset in the stack segment.
        /// </summary>
        [Register("SS_LIMIT", Group = "Segment cache", DisplayOrder = 8, Description = "SS hidden limit", BitWidth = 32, IsReadOnly = true)]
        public uint SsLimit => State.SsLimit;

        /// <summary>
        /// SS access rights — the descriptor's access byte (low) and flags (high); the B flag picks a 16- or 32-bit stack.
        /// </summary>
        [Register("SS_ACCESS", Group = "Segment cache", DisplayOrder = 9, Description = "SS hidden access rights (access byte, flags)", BitWidth = 16, IsReadOnly = true)]
        public ushort SsAccess => State.SsAccess;

        /// <summary>
        /// FS base — the linear address the FS segment starts at (80386+).
        /// </summary>
        [Register("FS_BASE", Group = "Segment cache", DisplayOrder = 10, Description = "FS hidden base, linear (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint FsBase => State.FsBase;

        /// <summary>
        /// FS limit — the last valid offset in the FS segment (80386+).
        /// </summary>
        [Register("FS_LIMIT", Group = "Segment cache", DisplayOrder = 11, Description = "FS hidden limit (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint FsLimit => State.FsLimit;

        /// <summary>
        /// GS base — the linear address the GS segment starts at (80386+).
        /// </summary>
        [Register("GS_BASE", Group = "Segment cache", DisplayOrder = 12, Description = "GS hidden base, linear (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint GsBase => State.GsBase;

        /// <summary>
        /// GS limit — the last valid offset in the GS segment (80386+).
        /// </summary>
        [Register("GS_LIMIT", Group = "Segment cache", DisplayOrder = 13, Description = "GS hidden limit (80386+)", BitWidth = 32, IsReadOnly = true)]
        public uint GsLimit => State.GsLimit;

        // ── IP / FLAGS ──────────────────────────────────────────────────

        /// <summary>
        /// Instruction pointer (offset within CS). <see cref="RegistersBase.PC"/>
        /// is <c>uint</c> on the base class so every CPU has a common surface;
        /// we forward to the 16-bit <see cref="CpuState8086.IP"/> field and
        /// clamp on write.
        /// </summary>
        [Register("IP", Group = "Core", DisplayOrder = 0, Description = "Instruction Pointer", IsPC = true, IsAddressRegister = true, BitWidth = 16)]
        public override uint PC
        {
            get => State.IP;
            set
            {
                State.IP = (ushort)value;
                MemoryAccess.DropFetchBlock(ref State);
            }
        }

        /// <summary>Convenience accessor mirroring the silicon name <c>IP</c>; same value as <see cref="PC"/>.</summary>
        public ushort IP
        {
            get => State.IP;
            set
            {
                State.IP = value;
                MemoryAccess.DropFetchBlock(ref State);
            }
        }

        /// <summary>
        /// Packed 16-bit FLAGS word with the 8086 reserved-bit baseline applied
        /// (bit 1 = 1, bits 12–15 = 1). Overrides the <c>uint</c> base
        /// <see cref="RegistersBase.FLAGS"/> so the debugger UI sees the
        /// 8086-specific layout.
        /// </summary>
        [Register("FLAGS", Group = "Status", DisplayOrder = 0, Description = "CPU Status / Flags Register", IsFlagsRegister = true, BitWidth = 16, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS
        {
            get => FlagCompute.PackFlags(ref State);
            set => FlagCompute.UnpackFlags(ref State, (ushort)value);
        }

        /// <summary>Convenience accessor returning <see cref="FLAGS"/> as a 16-bit unsigned short — the natural width on 8086 silicon.</summary>
        public ushort FLAGS16
        {
            get => FlagCompute.PackFlags(ref State);
            set => FlagCompute.UnpackFlags(ref State, value);
        }

        // ── Individual flag bits — pass-throughs ────────────────────────

        /// <summary>Carry flag.</summary>
        public bool CF { get => State.CF; set => State.CF = value; }
        /// <summary>Parity flag (low byte).</summary>
        public bool PF { get => State.PF; set => State.PF = value; }
        /// <summary>Auxiliary carry flag.</summary>
        public bool AF { get => State.AF; set => State.AF = value; }
        /// <summary>Zero flag.</summary>
        public bool ZF { get => State.ZF; set => State.ZF = value; }
        /// <summary>Sign flag.</summary>
        public bool SF { get => State.SF; set => State.SF = value; }
        /// <summary>Trap flag.</summary>
        public bool TF { get => State.TF; set => State.TF = value; }
        /// <summary>Interrupt-enable flag.</summary>
        public bool IF { get => State.IF; set => State.IF = value; }
        /// <summary>Direction flag.</summary>
        public bool DF { get => State.DF; set => State.DF = value; }
        /// <summary>Overflow flag.</summary>
        public bool OF { get => State.OF; set => State.OF = value; }

        // ── Misc ────────────────────────────────────────────────────────

        /// <summary>Cycles remaining on the current instruction — placeholder for the eventual cycle-accurate mode.</summary>
        public int Cycles { get => State.Cycles; set => State.Cycles = value; }

        /// <summary>Monotonic retired-instruction counter since last reset.</summary>
        public long TotalInstructionsExecuted
        {
            get => State.TotalInstructionsExecuted;
            set => State.TotalInstructionsExecuted = value;
        }

        /// <summary>
        /// Hardware-reset the register file to documented power-on values.
        /// Per the Intel 8086 datasheet, after RESET the CPU starts executing
        /// at <c>FFFF:0000</c> (linear <c>0xFFFF0</c>, 16 bytes below the top
        /// of the 1 MB address space — the BIOS reset vector). FLAGS are
        /// cleared (apart from the always-set reserved bits) and the segment
        /// registers other than CS are zero. The segment-override prefix
        /// tracker resets to <c>-1</c> (no override).
        /// </summary>
        public void ResetRegs()
        {
            State = default;
            State.CS = 0xFFFF;
            State.IP = 0x0000;
            // SS / DS / ES default to 0 per silicon.
            State.SegmentOverride = -1;
            // Per-CPU default operand / address sizes. Real-mode reset on
            // EVERY x86 generation (including 80386+) starts in 16-bit
            // operand / 16-bit address mode — the 0x66 / 0x67 prefixes
            // and the protected-mode segment-descriptor D bit are the
            // only things that promote them to 32 bits. The legacy
            // CpuX86 holds the same invariant in its currentMode field.
            State.OperandSize = 2;
            State.AddressSize = 2;
        }
    }
}
