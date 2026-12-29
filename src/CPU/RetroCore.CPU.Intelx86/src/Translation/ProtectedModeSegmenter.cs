//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Phase C-5 (2026-05-18) — protected-mode segmentation unit, the
    /// Option-E <see cref="IAddressTranslator"/> that <see cref="Cpu8086"/>
    /// swaps in when <c>CR0.PE</c> flips from 0 to 1. Consumes the shadow
    /// descriptor cache (CpuState <c>{Cs,Ds,Es,Ss,Fs,Gs}{Base,Limit,Access}</c>)
    /// that the Phase C-4 <see cref="SegmentLoader"/> populates whenever a
    /// segment register is loaded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Translation pipeline:</b>
    /// </para>
    /// <list type="number">
    ///   <item><description>Identify the active shadow descriptor.
    ///   <c>sideChannel</c> arrives as the 16-bit selector value (the
    ///   semantics inherited from <see cref="RealModeSegmenter"/>). Scan
    ///   the six segment registers in (CS, DS, ES, SS, FS, GS) priority
    ///   order to find the one currently holding the selector. The
    ///   shadow at that slot is the descriptor parsed at the last
    ///   segment load.</description></item>
    ///   <item><description>Limit check. virtualAddr greater than shadow.Limit
    ///   raises <see cref="TranslationFault.ProtectionError"/>. Phase C-5 v1
    ///   does NOT enforce expand-down (stack) limit semantics — those
    ///   land with Phase C-6 when LAR/LSL/VERR/VERW are upgraded. A
    ///   dedicated <c>SegmentLimit</c> enum value can be added to the
    ///   shared <c>TranslationFault</c> when Phase C-7 wires #GP delivery.</description></item>
    ///   <item><description>Present check. <c>Access.P = 0</c> raises
    ///   <see cref="TranslationFault.ProtectionError"/> — happens when
    ///   a null selector was loaded into DS/ES/FS/GS or when the
    ///   descriptor's P bit is clear.</description></item>
    ///   <item><description>Linear address = <c>shadow.Base + virtualAddr</c>.
    ///   No paging in v1 — <c>CR0.PG</c> handling lands with Phase C-5b.</description></item>
    /// </list>
    /// <para>
    /// <b>Why the six-register scan.</b> The IAddressTranslator contract
    /// passes a single <c>int sideChannel</c>. RealModeSegmenter inherited
    /// that as the selector VALUE; we keep the same shape so callers in
    /// <see cref="MemoryAccess"/> need no changes. A future C-6 / C-7
    /// refactor could pass a segment INDEX (0..5) directly to avoid the
    /// scan; for v1 the scan is cheap (6 ushort compares, branch
    /// predictor friendly because most ops use DS) and the code path is
    /// not exercised on real-mode SST tests.
    /// </para>
    /// <para>
    /// <b>Page-table walk (CR0.PG = 1).</b> The
    /// <see cref="TranslateInner"/> body returns the linear address as the
    /// physical address when CR0.PG is clear. When CR0.PG is set it walks the
    /// page directory at CR3, then the page table (Phase C-5b; 4 MB pages from
    /// Phase C-15), with the 80486's 32-entry TLB from that level on and a
    /// one-entry TLB below it. The processor's own
    /// accesses to the GDT, LDT, IDT and TSS use the same walk through
    /// <see cref="TranslateLinear"/> (see <see cref="SystemMemory"/>).
    /// </para>
    /// </remarks>
    public sealed class ProtectedModeSegmenter : IAddressTranslator
    {
        private readonly Cpu8086 _cpu;

        // The 80486 TLB for 4 KB pages (2026-11-11). i486 Programmer's Reference Manual (1992)
        // 10.6.1: "a four-way set-associative memory ... eight sets of four data entries"; linear
        // address bits 12-14 select the set, the tag is bits 15-31, each entry has a valid bit and
        // the D, U/S and R/W attributes, and each set has three pseudo-LRU bits. The replacement
        // rules are the on-chip cache's (i486 data sheet, April 1989, 5.5 and 5.8): an invalid
        // entry is used first, checked in the order L0, L1, L2, L3; with all four valid, B0 = 0
        // picks the L0:L1 pair and then B1 = 0 picks L0, else L1; B0 = 1 picks L2:L3 and then
        // B2 = 0 picks L2, else L3. Every hit or fill sets B0 = 1 for L0 or L1 and 0 for L2 or L3,
        // B1 = 1 for L0 and 0 for L1, B2 = 1 for L2 and 0 for L3. A flush clears every valid bit
        // and every LRU bit. Index of an entry = set * 4 + way. Used from the 80486 on; the 80386
        // keeps the single entry below (Nuget/BUGS.md, "80386 TLB").
        private const int TlbSets = 8;
        private const int TlbWays = 4;
        private readonly uint[] _tlb486VPage = new uint[TlbSets * TlbWays];     // linear >> 12 (tag and set bits)
        private readonly uint[] _tlb486Frame = new uint[TlbSets * TlbWays];     // physical page base (frame << 12)
        private readonly bool[] _tlb486Valid = new bool[TlbSets * TlbWays];
        private readonly bool[] _tlb486Writable = new bool[TlbSets * TlbWays];  // R/W of the PDE AND the PTE
        private readonly bool[] _tlb486User = new bool[TlbSets * TlbWays];      // U/S of the PDE AND the PTE
        private readonly bool[] _tlb486Dirty = new bool[TlbSets * TlbWays];     // the PTE's D bit
        private readonly bool[] _tlb486Global = new bool[TlbSets * TlbWays];    // PTE.G with CR4.PGE (later CPUs; survives a NonGlobal flush)
        private readonly byte[] _tlb486Lru = new byte[TlbSets];                 // bit 0 = B0, bit 1 = B1, bit 2 = B2

        // Two more bits of an _tlb486Lru byte tell the debugger's watch which set was used last: Touch486 always changes
        // them, in the same store, so they cost nothing. ForgetUsedEntries clears the first and sets the second;
        // Touch486 then either sets the first or clears the second.
        private const byte UsedSet = 0x80;
        private const byte UsedClear = 0x40;

        // The page LinearOfLastAccess found last, for the other bytes of the same access.
        private uint _usedVPage;
        private uint _usedPPage;

        // Phase C-5b (2026-05-18) — a single entry: the 80386's 4 KB pages (its 32-entry TLB is
        // not modelled, BUGS.md "80386 TLB"), and on any level the 4 MB pages of CR4.PSE (a
        // Pentium feature; that CPU's own 4 MB TLB is not modelled either).
        private uint _tlbVPage;          // Virtual page number (linear >> 12); 0xFFFFFFFF = empty
        private uint _tlbPPage;          // Physical page number (frame << 12)
        private uint _tlbPageMask;       // 0xFFF for 4 KB; 0x3FFFFF for 4 MB superpages (Phase C-15)
        private bool _tlbWritable;       // R/W of the PDE AND the PTE (both must allow a write)
        private bool _tlbUserAccess;     // U/S of the PDE AND the PTE (both must allow user level)
        private bool _tlbDirty;          // the PTE's D bit is already set (a write needs no walk to set it)
        private bool _tlbGlobal;         // Phase C-15 — PTE.G (or 4MB-PDE.G) flag; survives NonGlobal flushes when CR4.PGE=1

        /// <summary>Virtual-memory-watchpoint event. Stub for symmetry with the SPARC / 68030 MMUs; never raised in Phase C-5 v1.</summary>
        public event MemoryAccessedHandler? VirtualMemoryAccessed;

        /// <summary>
        /// Construct a protected-mode segmenter bound to a specific
        /// <see cref="Cpu8086"/> instance. The segmenter reads shadow
        /// descriptors from that CPU's <c>Registers.State</c> on every
        /// translate. One segmenter per CPU; not shareable across CPUs.
        /// </summary>
        public ProtectedModeSegmenter(Cpu8086 cpu)
        {
            _cpu = cpu;
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            return TranslateInner(virtualAddr, kind, sideChannel,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            _ = contextOverride;
            return TranslateInner(virtualAddr, kind, sideChannel,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => TranslateInner(virtualAddr, kind, sideChannel,
                out physicalAddr, out space, out fault);

        /// <inheritdoc/>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            _ = context;
            // Single-context CPU, so ByContext == All.
            switch (scope)
            {
                case FlushScope.All:
                case FlushScope.ByContext:
                    _tlbVPage = 0xFFFFFFFFu;
                    Flush486(false);
                    break;
                case FlushScope.NonGlobal:
                    // Phase C-15 — global pages (PTE.G + CR4.PGE) survive
                    // NonGlobal flushes (Intel SDM Vol 3A §4.10.4).
                    if (!_tlbGlobal)
                    {
                        _tlbVPage = 0xFFFFFFFFu;
                    }
                    Flush486(true);
                    break;
                case FlushScope.ByVirtualAddress:
                    // INVLPG: the entry for this page, if there is one (i486 PRM 5.3.5). The single
                    // entry may hold a 4 MB page, so it is matched on its own page size.
                    if (_tlbVPage != 0xFFFFFFFFu && ((virtualAddr ^ (_tlbVPage << 12)) & ~_tlbPageMask) == 0)
                    {
                        _tlbVPage = 0xFFFFFFFFu;
                    }
                    uint vpage = virtualAddr >> 12;
                    int first = (int)(vpage & (TlbSets - 1)) * TlbWays;
                    for (int i = first; i < first + TlbWays; i++)
                    {
                        if (_tlb486Valid[i] && _tlb486VPage[i] == vpage)
                        {
                            _tlb486Valid[i] = false;
                        }
                    }
                    break;
            }
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _tlbVPage = 0xFFFFFFFFu;
            Flush486(false);
            _ = VirtualMemoryAccessed;
        }

        /// <summary>
        /// Translate a whole multi-byte operand at once when it can be: every byte inside the
        /// segment limit, all of it on one page, and the access allowed.
        /// </summary>
        /// <remarks>
        /// The processor looks a page up once per access, not once per byte (i486 PRM, the
        /// TLB: "the processor refers to the TLB for each memory reference"). On success the
        /// bytes of the operand are at <paramref name="physicalAddr"/> onwards, in order. On
        /// any other outcome (a page crossing, a byte past the limit, a fault of any kind) it
        /// returns false and the caller translates byte by byte as before, which raises the
        /// fault exactly as it always did. What a failed attempt leaves behind is what the
        /// byte-by-byte path's first byte leaves too (CR2, the accessed bit), so nothing
        /// differs from before.
        /// </remarks>
        /// <param name="offset">
        /// The operand's offset in its segment.
        /// </param>
        /// <param name="length">
        /// The operand's size in bytes, 2 or 4.
        /// </param>
        /// <param name="kind">
        /// Read or write.
        /// </param>
        /// <param name="segReg">
        /// The segment register, one of <see cref="SegmentRegisterIndex"/>.
        /// </param>
        /// <param name="physicalAddr">
        /// The physical address of the operand's first byte, on success.
        /// </param>
        /// <param name="space">
        /// The physical address space, on success.
        /// </param>
        /// <returns>
        /// True when the whole operand translated in one step.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TranslateSpan(
            uint offset, uint length, AccessKind kind, byte segReg,
            out uint physicalAddr, out int space)
        {
            uint last = offset + length - 1;
            if (last < offset)
            {
                physicalAddr = 0;
                space = 0;
                return false;   // the offset wraps past 4 GB: the byte path handles it
            }
            ref CpuState8086 s = ref _cpu.Registers.State;
            if (!SegmentLinear(ref s, offset, last, kind, segReg, out uint linear, out _))
            {
                physicalAddr = 0;
                space = 0;
                return false;
            }
            if ((linear & 0xFFFu) + length - 1 > 0xFFFu)
            {
                physicalAddr = 0;
                space = 0;
                return false;   // crosses into the next page: two lookups, done byte by byte
            }
            if (((s.CR0 >> 31) & 1u) == 0)
            {
                // The board's A20 gate acts on the physical address; inside one page bit 20
                // is the same for every byte.
                physicalAddr = linear & ~s.A20ClearMask;
                space = 0;
                return true;
            }
            bool walked = WalkPageTables(linear, kind, Instructions.Instructions.PagingAccessIsUser(ref s), ref s, out physicalAddr, out space, out _);
            physicalAddr &= ~s.A20ClearMask;
            return walked;
        }

        // ── Core translate ──────────────────────────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TranslateInner(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            ref CpuState8086 s = ref _cpu.Registers.State;
            return TranslateByte(ref s, virtualAddr, kind, SegmentRegisterIndex.FromSideChannel(ref s, sideChannel),
                out physicalAddr, out space, out fault);
        }

        /// <summary>
        /// Translates one offset through a named segment register: what <see cref="Translate"/> does once it
        /// has found the register. The processor's own accesses know their register and come straight here.
        /// </summary>
        /// <param name="s">The state of the processor this segmenter belongs to.</param>
        /// <param name="virtualAddr">Offset in the segment.</param>
        /// <param name="kind">Read, write or instruction fetch.</param>
        /// <param name="segReg">The segment register, one of <see cref="SegmentRegisterIndex"/>.</param>
        /// <param name="physicalAddr">The physical address, 0 after a fault.</param>
        /// <param name="space">The physical address space.</param>
        /// <param name="fault">The fault, when there is one.</param>
        /// <returns>True when the access may go on.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool TranslateByte(
            ref CpuState8086 s, uint virtualAddr, AccessKind kind, byte segReg,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (!SegmentLinear(ref s, virtualAddr, virtualAddr, kind, segReg, out uint linear, out fault))
            {
                physicalAddr = 0;
                space = 0;
                return false;
            }

            // CR0.PG = 0 → linear is physical. CR0.PG = 1 → walk the
            // page tables rooted at CR3.
            if (((s.CR0 >> 31) & 1u) == 0)
            {
                // The board's A20 gate acts on the physical address (CpuState8086.A20ClearMask).
                physicalAddr = linear & ~s.A20ClearMask;
                space = 0;
                fault = TranslationFault.None;
                _ = kind;
                return true;
            }

            bool walked = WalkPageTables(linear, kind, Instructions.Instructions.PagingAccessIsUser(ref s), ref s, out physicalAddr, out space, out fault);
            // The gate is outside the processor, after paging: the TLB keeps the page frame
            // as the tables give it, and the gate takes bit 20 off what goes on the bus.
            physicalAddr &= ~s.A20ClearMask;
            return walked;
        }

        // The segment part of a translation: the descriptor's present bit, the limit for every
        // byte from firstOffset to lastOffset, and the write right; then the linear address of
        // the first byte. For one byte both offsets are the same.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool SegmentLinear(
            ref CpuState8086 s, uint firstOffset, uint lastOffset, AccessKind kind, byte segReg,
            out uint linear, out TranslationFault fault)
        {
            uint virtualAddr = firstOffset;

            // Which segment register the access goes through. The CPU's own
            // accesses tag the side channel with the register number (bits
            // 16-23), and that register's cached descriptor is the one used:
            // two registers can hold the same selector value with different
            // cached descriptors (80386 PRM §5.1.4 — each segment register has
            // its own invisible descriptor cache), so finding "a register that
            // holds this number" can pick the wrong base, limit or rights. A
            // bare selector (a test or a debugger, no tag) is matched against
            // CS, DS, SS, ES, FS, GS in that order.
            uint baseAddr;
            uint limit;
            ushort access;
            if (segReg != SegmentRegisterIndex.None)
            {
                SegmentRegisterIndex.Shadow(ref s, segReg, out baseAddr, out limit, out access);
            }
            else
            {
                // Selector not currently loaded into any segment register.
                // This is a contract violation from the caller; the safest
                // fallback is to treat it as not-present.
                linear = 0;
                fault = TranslationFault.ProtectionError;
                _ = kind;
                return false;
            }

            // Present check — Access low byte's bit 7 is the P flag.
            // Phase C-4 stores 0 access for null selectors so this trips
            // for unusable segments as well.
            if ((access & 0x80) == 0)
            {
                linear = 0;
                fault = TranslationFault.ProtectionError;
                _ = kind;
                return false;
            }

            // Decode the access-rights byte (shadow low byte): S, executable,
            // expand-down/conforming, writable/readable.
            byte ar = (byte)(access & 0xFF);
            bool isCode = (ar & 0x08) != 0;                 // bit 3 = executable
            bool expandDown = !isCode && (ar & 0x04) != 0;  // data bit 2 = expand-down

            // Limit check. virtualAddr is the offset within the segment; the
            // shadow stores the G-bit-expanded byte limit. An expand-down data
            // segment inverts the test — the VALID region lies ABOVE the limit
            // (used by downward-growing stacks). Every byte of the access must
            // pass: the first is the lowest offset and the last the highest.
            bool limitViolation = expandDown
                ? virtualAddr <= limit
                : lastOffset > limit;
            if (limitViolation)
            {
                linear = 0;
                fault = TranslationFault.ProtectionError;
                return false;
            }

            // Access-rights enforcement (Phase 3, Finding 5). x86 validates a
            // descriptor's TYPE at LOAD time and re-checks only the WRITE right
            // on each access against the cached shadow: a write to a read-only
            // data segment OR to ANY code segment faults. Reads and instruction
            // fetches are deliberately NOT re-validated here — during the
            // canonical "set PE then far-JMP" handshake CS still carries its
            // real-mode-style cached descriptor (not a code type) yet must keep
            // fetching until the far jump reloads it, exactly as real silicon
            // does. The write right is enforced on every write.
            if (kind == AccessKind.Write)
            {
                bool writableData = !isCode && (ar & 0x02) != 0;
                if (!writableData)
                {
                    linear = 0;
                    fault = TranslationFault.ProtectionError;
                    return false;
                }
            }

            linear = baseAddr + virtualAddr;
            fault = TranslationFault.None;
            return true;
        }

        /// <summary>
        /// Translate a LINEAR address (one that has already been through
        /// segmentation, or never had a segment) to a physical address. Used for
        /// the processor's own accesses to the GDT, LDT, IDT and TSS, whose
        /// bases in GDTR / LDTR / IDTR / TR are linear (Intel SDM Vol 3A §3.5.1,
        /// §6.10, §7.2.1). With CR0.PG = 0 the linear address is the physical
        /// address; with CR0.PG = 1 it goes through the same page-table walk and
        /// TLB as a segment-relative access.
        /// </summary>
        /// <remarks>
        /// On a failed walk CR2 already holds <paramref name="linear"/> (set by
        /// the walk), and the caller raises #PF. These accesses are always
        /// supervisor level for paging, whatever the CPL (80386 Programmer's
        /// Reference Manual §6.4.3, "Overrides to Page Protection": "LDT, GDT,
        /// TSS, IDT references" are "checked as if they are privilege-level 0
        /// references, even if CPL = 3").
        /// </remarks>
        /// <param name="linear">The linear address.</param>
        /// <param name="kind">Read or write (a write sets the dirty bit, and faults on a read-only page when CR0.WP = 1).</param>
        /// <param name="physicalAddr">The physical address on success.</param>
        /// <param name="fault">The fault kind on failure.</param>
        /// <returns>True when the address translated.</returns>
        internal bool TranslateLinear(uint linear, AccessKind kind, out uint physicalAddr, out TranslationFault fault)
        {
            ref CpuState8086 s = ref _cpu.Registers.State;
            if (((s.CR0 >> 31) & 1u) == 0)
            {
                physicalAddr = linear & ~s.A20ClearMask;   // the board's A20 gate
                fault = TranslationFault.None;
                return true;
            }
            bool walked = WalkPageTables(linear, kind, false, ref s, out physicalAddr, out _, out fault);
            physicalAddr &= ~s.A20ClearMask;                // the board's A20 gate, after paging
            return walked;
        }

        /// <summary>
        /// Turn a LINEAR address into a physical one for the debugger, with no effect on the
        /// machine: no accessed or dirty bit is set, the TLB is neither read nor filled, CR2
        /// is not written, no fault is raised, and nothing that watches the bus sees the look.
        /// </summary>
        /// <remarks>
        /// The same tables as <see cref="WalkPageTables"/>: CR3 gives the page directory,
        /// linear bits 31-22 pick the directory entry and bits 21-12 the page-table entry
        /// (80386 Programmer's Reference Manual 1986, section 5.2 "Page Translation"); with
        /// CR4.PSE set a directory entry with PS = 1 maps a 4 MB page itself. Protection bits
        /// are not checked: the debugger may look at any page that is present. With
        /// CR0.PG = 0 the linear address is the physical address. The board's A20 gate is
        /// applied after paging, as on the processor's own accesses.
        /// </remarks>
        /// <param name="linear">The linear address.</param>
        /// <param name="physicalAddr">The physical address when the page is present.</param>
        /// <returns>True when the address maps to a present page.</returns>
        internal bool PeekLinearForDebugger(uint linear, out uint physicalAddr)
        {
            ref CpuState8086 s = ref _cpu.Registers.State;
            if (((s.CR0 >> 31) & 1u) == 0)
            {
                physicalAddr = linear & ~s.A20ClearMask;
                return true;
            }
            uint pde = PeekDword(ref s, (s.CR3 & 0xFFFFF000u) + (((linear >> 22) & 0x3FFu) << 2));
            if ((pde & 0x1u) == 0)
            {
                physicalAddr = 0;
                return false;
            }
            if (((s.CR4 >> 4) & 1u) != 0 && (pde & 0x80u) != 0)
            {
                physicalAddr = ((pde & 0xFFC00000u) | (linear & 0x3FFFFFu)) & ~s.A20ClearMask;
                return true;
            }
            uint pte = PeekDword(ref s, (pde & 0xFFFFF000u) + (((linear >> 12) & 0x3FFu) << 2));
            if ((pte & 0x1u) == 0)
            {
                physicalAddr = 0;
                return false;
            }
            physicalAddr = ((pte & 0xFFFFF000u) | (linear & 0xFFFu)) & ~s.A20ClearMask;
            return true;
        }

        /// <summary>
        /// Read the byte at a LINEAR address for the debugger (see
        /// <see cref="PeekLinearForDebugger"/>): 0xFF when the page is not present.
        /// </summary>
        /// <param name="linear">The linear address.</param>
        /// <returns>The byte, or 0xFF on a page that is not present.</returns>
        internal byte PeekLinearByteForDebugger(uint linear)
        {
            if (!PeekLinearForDebugger(linear, out uint physical))
            {
                return 0xFF;
            }
            ref CpuState8086 s = ref _cpu.Registers.State;
            return MemoryAccess.PeekBus(ref s, physical);
        }

        // ── Page-table walk (Phase C-5b, 2026-05-18) ────────────────────
        //
        // 32-bit paging: linear address split into 10-bit directory index
        // (bits 22..31), 10-bit table index (bits 12..21), 12-bit page
        // offset (bits 0..11). CR3 points at the page directory; each PDE
        // points at a page table; each PTE supplies the 20-bit page-frame
        // number for the physical address.
        //
        // PDE / PTE entry format (4 bytes, little-endian):
        //   bit 0      P     present
        //   bit 1      R/W   read=0 / read+write=1
        //   bit 2      U/S   supervisor=0 / user=1
        //   bit 3      PWT   page-level write-through (ignored)
        //   bit 4      PCD   page-level cache disable (ignored)
        //   bit 5      A     accessed (we set this on every hit per SDM)
        //   bit 6      D     dirty (we set on every write)
        //   bit 7      PS    page size (4 MB PDE; ignored — no PSE in v1)
        //   bits 12..31 PFN  page-frame number
        //
        // Faults:
        //   PDE.P=0 → PageFault (CR2 = linear, error code = 0)
        //   PTE.P=0 → PageFault
        //   Protection (80386 Programmer's Reference Manual §6.4.1-6.4.2): the
        //   PDE's and the PTE's U/S and R/W are combined, the stricter wins.
        //   At user level (CPL 3): U/S = 0 in either → SupervisorViolation;
        //   a write with R/W = 0 in either → WriteToReadOnly. At supervisor
        //   level (CPL 0-2) every page is readable and writable on the 80386;
        //   the 80486 adds CR0.WP (bit 16), and with it set a supervisor write
        //   to a read-only page faults too. Both protection faults set the
        //   error code's P bit.

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool WalkPageTables(
            uint linear, AccessKind kind, bool user, ref CpuState8086 s,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            space = 0;
            bool isWrite = kind == AccessKind.Write;

            // TLB hit fast path. Cached entry's page may be 4 KB or
            // (Phase C-15) 4 MB; mask is stored alongside the frame. The hit is
            // used only when the cached rights allow this access without a walk:
            // a user access to a supervisor page, a write the rights refuse, and
            // the first write to a page whose D bit is still clear all walk
            // again, so the checks below and the D-bit write always happen.
            uint vpage = linear >> 12;
            bool tlb486 = s.Level >= (byte)CpuLevel.Intel80486;
            if (tlb486)
            {
                int set = (int)(vpage & (TlbSets - 1));
                int first = set * TlbWays;
                for (int way = 0; way < TlbWays; way++)
                {
                    int i = first + way;
                    if (_tlb486Valid[i] && _tlb486VPage[i] == vpage
                        && (_tlb486User[i] || !user)
                        && (!isWrite || (_tlb486Dirty[i] && (_tlb486Writable[i] || !WriteNeedsRw(user, ref s)))))
                    {
                        Touch486(set, way);
                        physicalAddr = _tlb486Frame[i] | (linear & 0xFFFu);
                        fault = TranslationFault.None;
                        return true;
                    }
                }
            }
            if (vpage == _tlbVPage
                && (_tlbUserAccess || !user)
                && (!isWrite || (_tlbDirty && (_tlbWritable || !WriteNeedsRw(user, ref s)))))
            {
                physicalAddr = _tlbPPage | (linear & _tlbPageMask);
                fault = TranslationFault.None;
                return true;
            }

            uint pdBase = s.CR3 & 0xFFFFF000u;
            uint pdIndex = (linear >> 22) & 0x3FFu;
            uint pdeAddr = pdBase + (pdIndex << 2);
            uint pde = ReadDword(ref s, pdeAddr);

            if ((pde & 0x1u) == 0)
            {
                s.CR2 = linear;
                physicalAddr = 0;
                fault = TranslationFault.PageFault;
                return false;
            }

            // Phase C-15 — 4 MB superpages (CR4.PSE && PDE.PS).
            // Per Intel SDM Vol 3A §4.3 the PDE itself supplies the
            // 4 MB page frame; no PTE walk. PDE format with PS=1:
            //   bits 31..22 = high 10 bits of physical address
            //   bit 9       = global (when CR4.PGE=1)
            //   bits 22..12 = part of the address on PSE-36 (we ignore)
            bool pse = ((s.CR4 >> 4) & 1u) != 0;
            bool pgePde = ((s.CR4 >> 7) & 1u) != 0;
            if (pse && (pde & 0x80u) != 0)
            {
                bool user4M = (pde & 0x4u) != 0;
                bool writable4M = (pde & 0x2u) != 0;
                if (!CheckRights(linear, user4M, writable4M, isWrite, user, ref s, out fault))
                {
                    physicalAddr = 0;
                    return false;
                }
                // Mark accessed, and dirty on a write (PDE bits 5 and 6).
                uint pdeFlags4M = pde | 0x20u;
                if (isWrite) pdeFlags4M |= 0x40u;
                if (pdeFlags4M != pde)
                {
                    WriteDword(ref s, pdeAddr, pdeFlags4M);
                }
                uint frame4M = pde & 0xFFC00000u;
                physicalAddr = frame4M | (linear & 0x3FFFFFu);
                fault = TranslationFault.None;
                _tlbVPage = vpage;
                _tlbPPage = frame4M;
                _tlbPageMask = 0x3FFFFFu;
                _tlbWritable = writable4M;
                _tlbUserAccess = user4M;
                _tlbDirty = (pdeFlags4M & 0x40u) != 0;
                _tlbGlobal = pgePde && (pde & 0x100u) != 0;
                return true;
            }

            uint ptBase = pde & 0xFFFFF000u;
            uint ptIndex = (linear >> 12) & 0x3FFu;
            uint pteAddr = ptBase + (ptIndex << 2);
            uint pte = ReadDword(ref s, pteAddr);

            if ((pte & 0x1u) == 0)
            {
                s.CR2 = linear;
                physicalAddr = 0;
                fault = TranslationFault.PageFault;
                return false;
            }

            // The rights of the page: the PDE's and the PTE's combined, the
            // stricter of the two (80386 PRM §6.4.2).
            bool userOk = (pde & 0x4u) != 0 && (pte & 0x4u) != 0;
            bool writable = (pde & 0x2u) != 0 && (pte & 0x2u) != 0;
            if (!CheckRights(linear, userOk, writable, isWrite, user, ref s, out fault))
            {
                physicalAddr = 0;
                return false;
            }

            // Mark the PDE and the PTE accessed (Intel SDM Vol 3A §4.8); set the
            // PTE's dirty bit on a write. A fault above leaves both untouched.
            if ((pde & 0x20u) == 0)
            {
                WriteDword(ref s, pdeAddr, pde | 0x20u);
            }
            uint pteFlags = pte | 0x20u;
            if (isWrite) pteFlags |= 0x40u;
            if (pteFlags != pte)
            {
                WriteDword(ref s, pteAddr, pteFlags);
            }

            uint pframe = pte & 0xFFFFF000u;
            physicalAddr = pframe | (linear & 0xFFFu);
            fault = TranslationFault.None;

            // Update TLB. Phase C-15 — record global flag when
            // CR4.PGE=1 AND PTE.G=1 (bit 8) so subsequent NonGlobal
            // flushes preserve this entry.
            bool pgePte = ((s.CR4 >> 7) & 1u) != 0;
            if (tlb486)
            {
                Fill486(vpage, pframe, writable, userOk, (pteFlags & 0x40u) != 0, pgePte && (pte & 0x100u) != 0);
                return true;
            }
            _tlbVPage = vpage;
            _tlbPPage = pframe;
            _tlbPageMask = 0xFFFu;
            _tlbWritable = writable;
            _tlbUserAccess = userOk;
            _tlbDirty = (pteFlags & 0x40u) != 0;
            _tlbGlobal = pgePte && (pte & 0x100u) != 0;

            return true;
        }

        /// <summary>
        /// The linear address of the data access the processor has just made, for a debugger that watches the
        /// program's data.
        /// </summary>
        /// <remarks>
        /// The page is taken from the TLB entry the access used, so nothing has to be noted while no debugger
        /// watches. Two linear pages can be the same memory, and the entry says which one the program used. Of two
        /// entries used since the last call the one of the running code was used by a fetch. With paging off the
        /// physical address is the linear address, less bit 20 while the A20 gate is closed.
        /// </remarks>
        /// <param name="physical">The physical address that was on the bus.</param>
        /// <returns>The linear address.</returns>
        internal uint LinearOfLastAccess(uint physical)
        {
            ref CpuState8086 s = ref _cpu.Registers.State;
            if ((s.CR0 >> 31) == 0) return physical;
            uint page = physical & 0xFFFFF000u;
            uint gate = ~s.A20ClearMask;
            if (s.Level >= (byte)CpuLevel.Intel80486)
            {
                uint codePage = (s.CsBase + s.InstructionStartEip) >> 12;
                bool found = false;
                for (int set = 0; set < TlbSets; set++)
                {
                    byte lru = _tlb486Lru[set];
                    if ((lru & (UsedSet | UsedClear)) == UsedClear) continue;
                    int way = (lru & 1) != 0 ? ((lru & 2) != 0 ? 0 : 1) : ((lru & 4) != 0 ? 2 : 3);
                    int i = set * TlbWays + way;
                    if (!_tlb486Valid[i] || (_tlb486Frame[i] & gate) != page) continue;
                    if (found && _tlb486VPage[i] == codePage) continue;
                    _usedVPage = _tlb486VPage[i];
                    _usedPPage = page;
                    found = true;
                }
                ForgetUsedEntries();
                if (found || _usedPPage == page) return (_usedVPage << 12) | (physical & 0xFFFu);
            }
            uint frame = (_tlbPPage | ((_tlbVPage << 12) & _tlbPageMask)) & 0xFFFFF000u & gate;
            return frame == page ? (_tlbVPage << 12) | (physical & 0xFFFu) : physical;
        }

        /// <summary>
        /// Starts looking for the entry the next access uses (<see cref="LinearOfLastAccess"/>).
        /// </summary>
        internal void ForgetUsedEntries()
        {
            for (int set = 0; set < TlbSets; set++)
            {
                _tlb486Lru[set] = (byte)((_tlb486Lru[set] & ~UsedSet) | UsedClear);
            }
        }

        // Loads a walked 4 KB page into the 80486 TLB. A page already in its set (walked again
        // because its entry refused the access, or to set its dirty bit) is updated in its own
        // way, so the set never holds two entries with one tag; otherwise the first invalid way in
        // the order L0, L1, L2, L3, and with all four valid the way the pseudo-LRU bits pick
        // (i486 data sheet, April 1989, 5.5 and Figure 5.2).
        private void Fill486(uint vpage, uint frame, bool writable, bool user, bool dirty, bool global)
        {
            int set = (int)(vpage & (TlbSets - 1));
            int first = set * TlbWays;
            int way = -1;
            for (int w = 0; w < TlbWays && way < 0; w++)
            {
                if (_tlb486Valid[first + w] && _tlb486VPage[first + w] == vpage)
                {
                    way = w;
                }
            }
            for (int w = 0; w < TlbWays && way < 0; w++)
            {
                if (!_tlb486Valid[first + w])
                {
                    way = w;
                }
            }
            if (way < 0)
            {
                byte lru = _tlb486Lru[set];
                if ((lru & 1) == 0)
                {
                    way = (lru & 2) == 0 ? 0 : 1;   // B0 = 0: L0 or L1, B1 picks
                }
                else
                {
                    way = (lru & 4) == 0 ? 2 : 3;   // B0 = 1: L2 or L3, B2 picks
                }
            }
            int i = first + way;
            _tlb486VPage[i] = vpage;
            _tlb486Frame[i] = frame;
            _tlb486Valid[i] = true;
            _tlb486Writable[i] = writable;
            _tlb486User[i] = user;
            _tlb486Dirty[i] = dirty;
            _tlb486Global[i] = global;
            Touch486(set, way);
        }

        // The LRU bits after a hit on, or a fill of, one way of a set (i486 data sheet 5.5): B0 = 1
        // for L0 or L1 and 0 for L2 or L3; B1 = 1 for L0 and 0 for L1; B2 = 1 for L2 and 0 for L3.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Touch486(int set, int way)
        {
            byte lru = _tlb486Lru[set];
            switch (way)
            {
                case 0: lru = (byte)(lru | 0x3 | UsedSet); break;
                case 1: lru = (byte)((lru | 0x1 | UsedSet) & ~0x2); break;
                case 2: lru = (byte)((lru & ~0x1) | 0x4 | UsedSet); break;
                default: lru = (byte)(lru & ~(0x5 | UsedClear)); break;
            }
            _tlb486Lru[set] = lru;
        }

        // Empties the 80486 TLB: every valid bit and every LRU bit cleared (i486 PRM 10.6.2, data
        // sheet 5.5). With keepGlobal (a NonGlobal flush on a CPU with CR4.PGE) the global entries
        // stay, and so do the LRU bits.
        private void Flush486(bool keepGlobal)
        {
            for (int i = 0; i < TlbSets * TlbWays; i++)
            {
                if (!keepGlobal || !_tlb486Global[i])
                {
                    _tlb486Valid[i] = false;
                }
            }
            if (!keepGlobal)
            {
                for (int set = 0; set < TlbSets; set++)
                {
                    _tlb486Lru[set] = 0;
                }
            }
        }

        /// <summary>
        /// True when a write needs the page's R/W bit: always at user level; at supervisor level
        /// only on an 80486 or later with CR0.WP (bit 16) set. The 80386 has no WP bit, and its
        /// supervisor writes ignore R/W (80386 PRM §6.4.1).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool WriteNeedsRw(bool user, ref CpuState8086 s)
        {
            // NOT SETTLED for the 486 (Nuget/BUGS.md, "CR0.WP on the 486"): this follows the
            // current Intel SDM, where WP protects every read-only page. The i486 PRM 1992 says
            // WP protects "user-mode, write-protected pages" (486prm.txt lines 8586-8589), which
            // would leave read-only supervisor pages writable by supervisor code.
            return user || (s.Level >= (byte)CpuLevel.Intel80486 && ((s.CR0 >> 16) & 1u) != 0);
        }

        /// <summary>
        /// Check an access against a page's combined rights. On a refusal CR2 is set to
        /// <paramref name="linear"/> and <paramref name="fault"/> says why: a user access to a
        /// supervisor page is <see cref="TranslationFault.SupervisorViolation"/>, a refused write is
        /// <see cref="TranslationFault.WriteToReadOnly"/> (both give a #PF with the P bit set).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CheckRights(uint linear, bool userOk, bool writable, bool isWrite, bool user, ref CpuState8086 s, out TranslationFault fault)
        {
            if (user && !userOk)
            {
                s.CR2 = linear;
                fault = TranslationFault.SupervisorViolation;
                return false;
            }
            if (isWrite && !writable && WriteNeedsRw(user, ref s))
            {
                s.CR2 = linear;
                fault = TranslationFault.WriteToReadOnly;
                return false;
            }
            fault = TranslationFault.None;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ReadDword(ref CpuState8086 s, uint physAddr)
        {
            // A page-table entry is read over the same address lines, so the board's A20
            // gate applies (an entry is four-byte aligned, so its bytes never straddle bit 20).
            physAddr &= ~s.A20ClearMask;
            byte b0 = MemoryAccess.ReadBusUnwatched(ref s, physAddr);
            byte b1 = MemoryAccess.ReadBusUnwatched(ref s, physAddr + 1);
            byte b2 = MemoryAccess.ReadBusUnwatched(ref s, physAddr + 2);
            byte b3 = MemoryAccess.ReadBusUnwatched(ref s, physAddr + 3);
            return (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
        }

        // ReadDword for the debugger: a page table is looked at, not read.
        private static uint PeekDword(ref CpuState8086 s, uint physAddr)
        {
            physAddr &= ~s.A20ClearMask;
            uint value = 0;
            for (uint i = 0; i < 4; i++) value |= (uint)MemoryAccess.PeekBus(ref s, physAddr + i) << (int)(8 * i);
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteDword(ref CpuState8086 s, uint physAddr, uint value)
        {
            physAddr &= ~s.A20ClearMask;   // the board's A20 gate, as in ReadDword
            MemoryAccess.WriteBusUnwatched(ref s, physAddr, (byte)value);
            MemoryAccess.WriteBusUnwatched(ref s, physAddr + 1, (byte)(value >> 8));
            MemoryAccess.WriteBusUnwatched(ref s, physAddr + 2, (byte)(value >> 16));
            MemoryAccess.WriteBusUnwatched(ref s, physAddr + 3, (byte)(value >> 24));
        }
    }
}
