//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /*
        Sun-2 MMU architecture (MC68010 / 24-bit virtual address space)
        ================================================================

        Reference: Engineering Manual for Sun 2/50, Oct 1984:
            https://bitsavers.org/pdf/sun/sun2/2_50/Engineering_Manual_for_Sun_2_50_Oct84.pdf

        The Sun-2 MMU provides address translation, protection, sharing, and
        memory allocation for multiple processes executing on the MC68010 CPU.

        Key parameters:
          - Virtual address: 24 bits (16 MB per context)
          - Page size: 2 KB (11-bit offset)
          - Pages per PMEG: 16 (4-bit PTE index)
          - Segments per context: 512 (9-bit segment index)
          - Contexts: 8 (two 3-bit context registers — separate user and system)
          - PMEGs: 256 (8-bit segment map entries)
          - Total PTEs: 4096 (256 PMEGs × 16 pages)

        Address breakdown:
          24-bit Virtual Address:
            23           15  14     11  10            0
           +---------------+--------+-----------------+
           | Segment Index | PTE    | Page Offset     |
           |  (9 bits)     | Index  |   (11 bits)     |
           |               |(4 bits)|                 |
           +---------------+--------+-----------------+

        Translation flow:
          1. Pick context register based on FC: supervisor (FC=5/6) uses
             contextSystem; user (FC=1/2) uses contextUser. Each is 3 bits.
          2. Segment index (9 bits) indexes segment map → PMEG number (0-255).
          3. PTE index (4 bits) indexes into PMEG → 32-bit PTE.
          4. Physical address = PTE.PGFRAME[11:0] << 11 | page_offset[10:0].
          5. PTE page type field selects target bus (OBMEM/OBIO/MBMEM/MBIO).

        PTE format (32-bit):
          31   30:25            24:22   21    20    19:12       11:0
         +----+-----------------+------+-----+-----+----------+----------+
         | V  |   SR SW SX UR UW UX    |PGTYPE| ACC | MOD |          | PGFRAME |
         +----+-----------------+------+-----+-----+----------+----------+

        Protection model (6-bit rwxrwx — distinct supervisor and user privileges):
          bit 30 SUPERVISOR_READ      bit 27 USER_READ
          bit 29 SUPERVISOR_WRITE     bit 26 USER_WRITE
          bit 28 SUPERVISOR_EXEC      bit 25 USER_EXEC

        A protection check fails if the bit corresponding to (current FC,
        access kind) is clear. Distinct from Sun-3's 2-bit SYSTEM/WRITE
        model — Sun-2 supports execute permission separately from read.

        Page types (PTE bits 24:22):
          0 = OBMEM   on-board memory (DRAM, framebuffer)
          1 = OBIO    on-board I/O
          2 = MBMEM   Multibus memory
          3 = MBIO    Multibus I/O

        Control space (FC=3, byte-addressed registers per Registers enum):
          0x000..0x003 = pagemap byte 3..0   (32-bit PTE, byte-addressed)
          0x004        = segmentmap high byte (always 0 on Sun-2)
          0x005        = segmentmap low byte  (PMEG number, 8-bit)
          0x006        = context high byte    (contextSystem, used by supervisor)
          0x007        = context low byte     (contextUser, used by user)

        See also:
          https://github.com/mamedev/mame/blob/master/src/mame/sun/sun2.cpp

        ──────────────────────────────────────────────────────────────────────
        Port note (2026-05): lifted from Emulated.HW/Sun/MMU/Sun2/Sun2MMU.cs
        as a sealed IAddressTranslator implementation for the Option E plug-in
        architecture. Companion to Sun3MMU.cs (same package, same shape).

        Differences from the legacy class:
          - Inheritance from IOMemoryBase dropped (FC=3 control-space chip
            wrappers will live in the Sun-2 machine port).
          - MapCpuAddress(va, CpuFunctionCode, isRead) became
            Translate(va, kind, fc, out pa, out space, out fault).
          - PageFault / ProtectionError mutable properties replaced by the
            canonical TranslationFault enum on the interface.
          - Sun-3 uses a single context register; Sun-2 has two
            (contextUser, contextSystem) — preserved here verbatim.
          - The PROM redirect (#if _map_rom_ block in legacy) is NOT in this
            translator. PROM-on-OBIO-page-0 routing lives in the Sun-2
            machine's bus dispatch (analogous to Sun-3's Enable register
            bootstrap PTEs).
    */

    /// <summary>
    /// Sun-2 PTE bit layout. See header for the full diagram.
    /// </summary>
    [Flags]
    public enum Sun2PteBits : uint
    {
        /// <summary>Page is valid.</summary>
        Valid           = 1u << 31,
        /// <summary>Supervisor read permission.</summary>
        SupervisorRead  = 1u << 30,
        /// <summary>Supervisor write permission.</summary>
        SupervisorWrite = 1u << 29,
        /// <summary>Supervisor execute permission (instruction fetch on FC=6).</summary>
        SupervisorExec  = 1u << 28,
        /// <summary>User read permission.</summary>
        UserRead        = 1u << 27,
        /// <summary>User write permission.</summary>
        UserWrite       = 1u << 26,
        /// <summary>User execute permission (instruction fetch on FC=2).</summary>
        UserExec        = 1u << 25,
        /// <summary>Accessed (referenced) bit — set by MMU on any successful access.</summary>
        Accessed        = 1u << 21,
        /// <summary>Modified bit — set by MMU on successful writes.</summary>
        Modified        = 1u << 20,
    }

    /// <summary>
    /// Sun-2 page types (bus selection via PTE bits 24:22). Returned as the
    /// <c>space</c> out parameter of <see cref="Sun2MMU.Translate"/>.
    /// </summary>
    public enum Sun2MemorySpace
    {
        /// <summary>On-board memory (DRAM, framebuffer).</summary>
        OBMEM = 0,
        /// <summary>On-board I/O.</summary>
        OBIO = 1,
        /// <summary>Multibus memory.</summary>
        MBMEM = 2,
        /// <summary>Multibus I/O.</summary>
        MBIO = 3,
    }

    /// <summary>
    /// Sun-2 custom MMU as a pluggable <see cref="IAddressTranslator"/>.
    ///
    /// <para>
    /// Two-level translation: an 8-context × 512-entry segment map maps
    /// segments to PMEGs (0–255), and a 256-PMEG × 16-entry page map holds
    /// 32-bit PTEs. Total state = 4 KiB segmap + 16 KiB pagemap = 20 KiB.
    /// Translation is a straight table walk — no software TLB at present.
    /// </para>
    ///
    /// <para>
    /// Distinct from Sun-3 in three ways the test surface should exercise:
    /// 24-bit VA (vs 28), 2 KB pages (vs 8 KB), 6-bit RWX/RWX protection
    /// (vs Sun-3's 2-bit SYSTEM/WRITE), and TWO context registers (one for
    /// user FCs 1/2, one for supervisor FCs 5/6 — vs Sun-3's single
    /// context that all FCs share).
    /// </para>
    /// </summary>
    public sealed class Sun2MMU : IAddressTranslator, IProgramNumberSource
    {
        private const int SegmapContexts = 8;
        private const int SegmapEntriesPerContext = 512;
        private const int SegmapTotal = SegmapContexts * SegmapEntriesPerContext;
        private const int PmegCount = 256;
        private const int PagesPerPmeg = 16;
        private const int TotalPTEs = PmegCount * PagesPerPmeg; // 4096
        private const int PageSizeLog2 = 11; // 2 KB pages
        private const int PageSize = 1 << PageSizeLog2;
        private const uint PageOffsetMask = PageSize - 1; // 0x7FF
        private const uint PteIndexMask = 0xF;
        private const uint SegmentIndexMask = 0x1FF; // 9 bits
        private const uint PgframeMask = 0xFFF; // 12 bits
        private const int PgTypeShift = 22;
        private const uint PgTypeMask = 0x01C0_0000; // bits 24:22

        // 68K function-code values (the side-channel int passed to Translate)
        private const int FcUserData = 1;
        private const int FcUserProgram = 2;
        private const int FcControlSpace = 3;
        private const int FcSupervisorData = 5;
        private const int FcSupervisorProgram = 6;

        // Sun-2 has TWO context registers — a key difference from Sun-3.
        // Supervisor FCs (5/6) use _contextSystem; user FCs (1/2) use _contextUser.
        private byte _contextUser;
        private byte _contextSystem;

        /// <summary>Flattened segment map: index = context * 512 + segindex.</summary>
        private readonly byte[] _segmapFlat = new byte[SegmapTotal];

        /// <summary>Page map: 4096 × 32-bit PTEs.</summary>
        private readonly uint[] _pagemap = new uint[TotalPTEs];

        /// <summary>Initialize MMU — empty segmap and pagemap. Both context registers start at 0.</summary>
        public Sun2MMU()
        {
            Reset();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Pre-translation event for virtual watchpoints. Off-path cost when
        /// no subscriber is one null-check + skip.
        /// </remarks>
#pragma warning disable CS0067 // Event is never used — fires from CPU's MemoryAccess once that path is wired.
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        /// <summary>User-mode context register (used by FC=1/2). 3 bits, 0–7.</summary>
        public byte ContextUser
        {
            get => _contextUser;
            set => _contextUser = (byte)(value & 0x07);
        }

        /// <summary>Supervisor-mode context register (used by FC=5/6). 3 bits, 0–7.</summary>
        public byte ContextSystem
        {
            get => _contextSystem;
            set => _contextSystem = (byte)(value & 0x07);
        }

        // The user context: the supervisor has a context register of its own.
        /// <inheritdoc/>
        public uint HighestProgramNumber => 7;

        /// <inheritdoc/>
        public bool TryGetProgramNumber(out uint number)
        {
            number = _contextUser;
            return true;
        }

        // ── IAddressTranslator ────────────────────────────────────────────

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            byte ctx = sideChannel >= FcSupervisorData ? _contextSystem : _contextUser;
            return Walk(virtualAddr, kind, sideChannel, ctx, updateRefMod: true,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(
            uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            byte ctx;
            if (contextOverride < 0)
            {
                ctx = sideChannel >= FcSupervisorData ? _contextSystem : _contextUser;
            }
            else
            {
                ctx = (byte)(contextOverride & 0x07);
            }
            return Walk(virtualAddr, kind, sideChannel, ctx, updateRefMod: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(
            uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            byte ctx = sideChannel >= FcSupervisorData ? _contextSystem : _contextUser;
            return Walk(virtualAddr, kind, sideChannel, ctx, updateRefMod: false,
                out physicalAddr, out space, out fault);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// No software TLB — translation walks the table on every access.
        /// PFLUSH-equivalent (no Sun-2 instruction maps to it; the legacy
        /// emulator uses context-register writes as implicit invalidations)
        /// is a no-op at this layer.
        /// </remarks>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            // No TLB to invalidate yet.
        }

        /// <inheritdoc/>
        public void Reset()
        {
            Array.Clear(_segmapFlat, 0, _segmapFlat.Length);
            Array.Clear(_pagemap, 0, _pagemap.Length);
            _contextUser = 0;
            _contextSystem = 0;
        }

        // ── Internal walker ──────────────────────────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool Walk(
            uint virtualAddr, AccessKind kind, int sideChannel, byte ctx, bool updateRefMod,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            physicalAddr = 0;
            space = 0;
            fault = TranslationFault.None;

            // FC=3 (control space) bypasses MMU entirely.
            if (sideChannel == FcControlSpace)
            {
                physicalAddr = virtualAddr;
                space = (int)Sun2MemorySpace.OBIO; // control-space access is informational; caller routes via FC=3
                return true;
            }

            uint pte = LoadPte(_segmapFlat, _pagemap, ctx, virtualAddr,
                out uint pageMapIndex, out _);

            // Invalid PTE — page fault (not classified as protection violation).
            if ((pte & (uint)Sun2PteBits.Valid) == 0)
            {
                fault = TranslationFault.PageFault;
                return false;
            }

            // Sun-2 6-bit RWX/RWX permission check.
            // FC -> required permission bit:
            //   FC=1 UserData      read  -> UserRead
            //   FC=1 UserData      write -> UserWrite
            //   FC=2 UserProgram   any   -> UserExec
            //   FC=5 SuperData     read  -> SupervisorRead
            //   FC=5 SuperData     write -> SupervisorWrite
            //   FC=6 SuperProgram  any   -> SupervisorExec
            bool isRead = kind != AccessKind.Write;
            bool permitted;
            TranslationFault permFault = TranslationFault.ProtectionError;
            switch (sideChannel)
            {
                case FcUserData:
                    if (isRead)
                    {
                        permitted = (pte & (uint)Sun2PteBits.UserRead) != 0;
                    }
                    else
                    {
                        permitted = (pte & (uint)Sun2PteBits.UserWrite) != 0;
                        // Distinguish "user write to a page that's user-readable but not user-writable"
                        // from a general supervisor / unrelated denial — emit WriteToReadOnly for the
                        // common case where the page allows reads but not writes.
                        if (!permitted && (pte & (uint)Sun2PteBits.UserRead) != 0)
                        {
                            permFault = TranslationFault.WriteToReadOnly;
                        }
                    }
                    // If the page is supervisor-only (no user bits at all), call it SupervisorViolation
                    // so a watchpoint / debugger can distinguish.
                    if (!permitted && (pte & 0x0E00_0000u) == 0)
                    {
                        permFault = TranslationFault.SupervisorViolation;
                    }
                    break;

                case FcUserProgram:
                    permitted = (pte & (uint)Sun2PteBits.UserExec) != 0;
                    if (!permitted && (pte & 0x0E00_0000u) == 0)
                    {
                        permFault = TranslationFault.SupervisorViolation;
                    }
                    break;

                case FcSupervisorData:
                    if (isRead)
                    {
                        permitted = (pte & (uint)Sun2PteBits.SupervisorRead) != 0;
                    }
                    else
                    {
                        permitted = (pte & (uint)Sun2PteBits.SupervisorWrite) != 0;
                        if (!permitted && (pte & (uint)Sun2PteBits.SupervisorRead) != 0)
                        {
                            permFault = TranslationFault.WriteToReadOnly;
                        }
                    }
                    break;

                case FcSupervisorProgram:
                    permitted = (pte & (uint)Sun2PteBits.SupervisorExec) != 0;
                    break;

                default:
                    // Unknown FC — treat as protection error.
                    permitted = false;
                    break;
            }

            if (!permitted)
            {
                fault = permFault;
                return false;
            }

            // Update statistics — accessed bit on every successful access; modified on writes.
            // Skipped for TranslateAtContext / TestAddress (debugger inspection MUST be
            // side-effect-free from the program's viewpoint).
            if (updateRefMod)
            {
                uint amBits = (uint)Sun2PteBits.Accessed;
                if (!isRead) amBits |= (uint)Sun2PteBits.Modified;
                uint cur = _pagemap[pageMapIndex];
                if ((cur & amBits) != amBits)
                {
                    _pagemap[pageMapIndex] = cur | amBits;
                }
            }

            // Extract page type (bus routing) and physical address.
            space = (int)((pte & PgTypeMask) >> PgTypeShift);
            uint pgframe = pte & PgframeMask;
            physicalAddr = (pgframe << PageSizeLog2) | (virtualAddr & PageOffsetMask);
            return true;
        }

        /// <summary>Virt→PTE: one segmap fetch + one pagemap read.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint LoadPte(byte[] segmapFlat, uint[] pagemap, byte context3, uint va,
            out uint pageMapIndex, out byte pmeg)
        {
            // VA[23:15] → 9-bit segment index (512 segments per context).
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            pmeg = segmapFlat[(context3 * SegmapEntriesPerContext) + segindex];
            // PMEG << 4 | VA[14:11] → page map index.
            pageMapIndex = ((uint)pmeg << 4) | ((va >> PageSizeLog2) & PteIndexMask);
            return pagemap[pageMapIndex];
        }

        // ── FC=3 control-space access (called by chip wrappers in the Sun-2 machine package) ──
        // Sun-2 segmap / pagemap accesses use the USER context register
        // (per the legacy code, contextUser & 0x07) regardless of which FC
        // the access came in on. This is a Sun-2 hardware quirk — Sun-3
        // and later use the active context.

        /// <summary>Read the segment map entry for a virtual address (FC=3 SEGMAP register access). Uses USER context per Sun-2 hardware behaviour.</summary>
        public byte ReadSegmap(uint va)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            return _segmapFlat[(_contextUser * SegmapEntriesPerContext) + segindex];
        }

        /// <summary>Write the segment map entry for a virtual address (FC=3 SEGMAP register access). Uses USER context per Sun-2 hardware behaviour.</summary>
        public void WriteSegmap(uint va, byte pmeg)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            _segmapFlat[(_contextUser * SegmapEntriesPerContext) + segindex] = (byte)(pmeg % PmegCount);
        }

        /// <summary>Read one byte of a page-table entry (FC=3 PGMAP register access). Byte index 0–3 within the 32-bit PTE, where index 0 is the high byte (bits 31:24).</summary>
        /// <param name="va">Virtual address — selects which PTE via the segmap walk.</param>
        /// <param name="byteIndex">0 = bits 31:24 (high), 1 = 23:16, 2 = 15:8, 3 = 7:0 (low).</param>
        public byte ReadPagemapByte(uint va, int byteIndex)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(_contextUser * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (va >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;
            uint pte = _pagemap[pageMapIndex];
            int shift = 24 - byteIndex * 8;
            return (byte)((pte >> shift) & 0xFF);
        }

        /// <summary>Write one byte of a page-table entry (FC=3 PGMAP register access).</summary>
        public void WritePagemapByte(uint va, int byteIndex, byte value)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(_contextUser * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (va >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;

            int shift = 24 - byteIndex * 8;
            uint mask = ~(0xFFu << shift);
            _pagemap[pageMapIndex] = (_pagemap[pageMapIndex] & mask) | ((uint)value << shift);
        }

        /// <summary>Read a full 32-bit page-table entry by virtual address using the USER context. Test/diagnostic helper.</summary>
        public uint ReadPte(uint va)
        {
            return LoadPte(_segmapFlat, _pagemap, _contextUser, va, out _, out _);
        }

        /// <summary>Write a full 32-bit page-table entry by virtual address using the USER context. Test/diagnostic helper.</summary>
        public void WritePte(uint va, uint pte)
        {
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(_contextUser * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (va >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;
            _pagemap[pageMapIndex] = pte;
        }

        // ── Diagnostics ──────────────────────────────────────────────────

        /// <summary>Diagnostic: dump MMU mapping info for a given VA using the appropriate context for the given FC.</summary>
        public string DumpMapping(uint va, int fc)
        {
            byte ctx = fc >= FcSupervisorData ? _contextSystem : _contextUser;
            uint segindex = (va >> (PageSizeLog2 + 4)) & SegmentIndexMask;
            byte pmeg = _segmapFlat[(ctx * SegmapEntriesPerContext) + segindex];
            uint pteIndex = (va >> PageSizeLog2) & PteIndexMask;
            uint pageMapIndex = ((uint)pmeg << 4) | pteIndex;
            uint pte = _pagemap[pageMapIndex];
            uint pgframe = pte & PgframeMask;
            byte pgtype = (byte)((pte & PgTypeMask) >> PgTypeShift);
            bool valid = (pte & (uint)Sun2PteBits.Valid) != 0;
            uint pa = (pgframe << PageSizeLog2) | (va & PageOffsetMask);
            return $"fc={fc} ctx={ctx} seg=0x{segindex:X3} pmeg=0x{pmeg:X2} pte[{pageMapIndex}]=0x{pte:X8} valid={valid} pgtype={pgtype} pgframe=0x{pgframe:X3} -> PA=0x{pa:X6}";
        }
    }
}
