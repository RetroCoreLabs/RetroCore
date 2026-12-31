//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /*
        SuperSPARC (TI TMS390Z50, "Viking") page descriptor cache, the TLB: 64 fully associative
        entries, and the two table pointers the MMU keeps beside them.

        Source: "The Viking Microprocessor (T.I. TMS390Z50) User Documentation", Sun part
        800-4510-02, Revision 2.00 of November 1, 1990:
          4.11.4  replacement (pages 88-89)
          4.11.5  the cached root pointer and level 2 pointer (page 89)
          4.11.6  hit criteria (page 90)
          4.11.7  probe and demap (pages 90-93)
          4.11.12 direct access through ASI 0x06 (pages 106-109)

        ASI 0x06: VA[17:12] entry, VA[10:8] what of it (Sel):
          0  virtual address tag, bits 31:12
          1  context tag, bits 15:0
          2  cached PTE: PPN 31:8, C 7, M 6, V 5 (in the place of R), ACC 4:2, level 1:0
          3  lock bit, bit 0
          4  root pointer, bits 31:2, with its valid bit(s) in 1:0
          5  level 2 table pointer
          6  virtual address of the level 2 table pointer, bits 31:18
        Sel 4 to 6 do not use the entry number. Sel 7 is not described.

        Not in the manual, and chosen here:
          - The entries at power-on: Table 4-1 does not name them. They start invalid. A reset clears
            the lock bits (page 89) and leaves the rest.
          - Two entries that match: "the result is undefined" (page 109). The lowest one is used.
        The two table pointers are kept and shown, but the table walk (Srmmu) starts from the
        context table every time and does not use them; it reads the same words from memory.
    */

    /// <summary>
    /// The 64-entry TLB of the SuperSPARC (TMS390Z50), with its replacement, probe, demap and diagnostic access.
    /// </summary>
    /// <remarks>
    /// Viking User Documentation (Sun 800-4510-02, rev 2.00), sections 4.11.4 to 4.11.7 and 4.11.12.
    /// </remarks>
    public sealed class SuperSparcTlb
    {
        /// <summary>
        /// The number of entries.
        /// </summary>
        public const int EntryCount = 64;

        // The cached PTE (page 108).
        private const uint PteValid = 1u << 5;
        private const uint PteModified = 1u << 6;
        private const uint PteLevelMask = 3u;
        private const uint PteReferenced = 1u << 5;           // in the memory format, where V is here
        private const uint EntryTypePte = 2u;
        private const uint EntryTypeMask = 3u;
        private const int FirstSupervisorAccess = 6;          // ACC 6 and 7: in every context

        private const int PageLevel = 3;                      // the level of a 4 KB page's PTE

        private const uint ContextMask = 0xFFFFu;
        private const uint PageTagMask = 0xFFFF_F000u;
        private const uint SegmentTagMask = 0xFFFC_0000u;
        private const uint RegionTagMask = 0xFF00_0000u;

        // Sel (page 107).
        private const int SelectVirtualAddress = 0;
        private const int SelectContext = 1;
        private const int SelectPte = 2;
        private const int SelectLock = 3;
        private const int SelectRootPointer = 4;
        private const int SelectLevel2Pointer = 5;
        private const int SelectLevel2Address = 6;

        // Probe and demap types (pages 91 to 93).
        private const int TypeSegment = 1;
        private const int TypeRegion = 2;
        private const int TypeContext = 3;
        private const int TypeEntire = 4;

        // The virtual address bits an entry compares, by its level: 4 GB, 16 MB, 256 KB, 4 KB.
        private static readonly uint[] s_tagMaskByLevel = { 0u, RegionTagMask, SegmentTagMask, PageTagMask };

        private readonly uint[] _virtualAddress = new uint[EntryCount];
        private readonly uint[] _context = new uint[EntryCount];
        private readonly uint[] _pte = new uint[EntryCount];
        private readonly bool[] _locked = new bool[EntryCount];
        private readonly bool[] _used = new bool[EntryCount];
        private uint _rootPointer;

        private uint _level2Pointer;
        private uint _level2Address;

        // What the last searches found, one place for each of 64 page numbers. A search compares up to
        // 64 entries, and SunOS makes about 30 searches in 1000 instructions. An answer holds only while
        // _entryChanges stands still.
        private readonly FoundEntry[] _found = new FoundEntry[EntryCount];

        // Counts the changes to the address, context, valid bit or PTE of any entry. It starts at 1, so
        // that an empty place of _found never fits.
        private int _entryChanges = 1;

        /// <summary>
        /// The CPU's window on the data cache, closed for stores when <see cref="Generation"/> moves,
        /// or null.
        /// </summary>
        internal DataWindow? DataWindow;

        /// <summary>
        /// The MMU that keeps translations of its own for reads and fetches, or null. It hears of every
        /// entry that is given up and of every clearing of the used marks: the next access to such a page
        /// has to come here again, to walk the tables on the bus or to set its mark (4.11.4, page 88).
        /// </summary>
        internal Srmmu? ReadTranslations;

        /// <summary>
        /// Counts what can take the used mark from an entry or give a page another entry: a fill over
        /// a used entry, the clearing of the marks, a demap, a diagnostic store, a reset. While it
        /// stands still, a look-up that found an entry finds the same one again, with its mark set, and
        /// changes nothing.
        /// </summary>
        internal int Generation { get; private set; }

        /// <summary>
        /// A hardware reset: the lock bits are cleared (page 89); the entries stay.
        /// </summary>
        public void Reset()
        {
            NewGeneration();
            Array.Clear(_locked, 0, EntryCount);
        }

        /// <summary>
        /// Looks for the entry that maps an address (4.11.6, page 90) and notes its use.
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address.
        /// </param>
        /// <param name="context">
        /// The context register.
        /// </param>
        /// <returns>
        /// The entry number, or -1.
        /// </returns>
        public int Find(uint virtualAddr, uint context)
        {
            uint page = virtualAddr >> 12;
            ref FoundEntry found = ref _found[page & (EntryCount - 1)];
            if (found.EntryChanges == _entryChanges && found.Page == page && found.Context == context)
            {
                MarkUsed(found.Entry);
                return found.Entry;
            }
            int entry = Match(virtualAddr, context, anyContextForSupervisor: true);
            if (entry >= 0)
            {
                found.EntryChanges = _entryChanges;
                found.Page = page;
                found.Context = context;
                found.Entry = entry;
                MarkUsed(entry);
            }
            return entry;
        }

        /// <summary>
        /// The cached PTE of an entry, in the format of page 108.
        /// </summary>
        /// <param name="entry">
        /// The entry number.
        /// </param>
        /// <returns>
        /// PPN, C, M, V, ACC and the level.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint CachedPte(int entry)
        {
            return _pte[entry];
        }

        /// <summary>
        /// Puts the PTE of a finished table walk in the TLB, over the entry that already maps the address or else over the one the replacement rule gives (4.11.4).
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address that missed.
        /// </param>
        /// <param name="context">
        /// The context register.
        /// </param>
        /// <param name="pte">
        /// The PTE as in memory, with its M bit after the access.
        /// </param>
        /// <param name="level">
        /// The table level of the PTE, 0 to 3.
        /// </param>
        /// <remarks>
        /// With every entry locked nothing is stored (page 89). The real processor then walks the
        /// tables for ever; here the access goes on with the PTE the walk found.
        /// </remarks>
        public void Fill(uint virtualAddr, uint context, uint pte, int level)
        {
            int entry = Match(virtualAddr, context, anyContextForSupervisor: true);
            bool another = entry < 0;
            if (another)
            {
                entry = ChooseVictim();
                if (entry < 0)
                {
                    return;
                }
            }
            // A page that comes in over an entry without a used mark takes nothing from a store that
            // is remembered: the store set the mark of its own entry, and a mark goes only with a new
            // generation. A larger page can lie over the page of such a store and be found first, and
            // the store then has to set its M bit.
            if (!another || _used[entry] || level != PageLevel)
            {
                NewGeneration();
            }
            ForgetReadsOf(entry, another, level);
            _entryChanges++;
            _virtualAddress[entry] = virtualAddr & PageTagMask;
            _context[entry] = context & ContextMask;
            _pte[entry] = (pte & ~(EntryTypeMask | PteReferenced)) | PteValid | (uint)level;
            _used[entry] = false;
            MarkUsed(entry);
        }

        /// <summary>
        /// Keeps the root pointer a table walk used (4.11.5).
        /// </summary>
        /// <param name="pointer">
        /// The level 0 table pointer.
        /// </param>
        public void KeepRootPointer(uint pointer)
        {
            _rootPointer = pointer;
        }

        /// <summary>
        /// Keeps the level 2 table pointer a table walk used, with its address tag (4.11.5).
        /// </summary>
        /// <param name="virtualAddr">
        /// The virtual address of the walk.
        /// </param>
        /// <param name="pointer">
        /// The level 2 table pointer.
        /// </param>
        public void KeepLevel2Pointer(uint virtualAddr, uint pointer)
        {
            _level2Address = virtualAddr & SegmentTagMask;
            _level2Pointer = pointer;
        }

        /// <summary>
        /// A store to the context register or the context table pointer: the two kept table pointers are no longer valid (page 89).
        /// </summary>
        public void DropPointers()
        {
            _rootPointer &= ~EntryTypeMask;
            _level2Pointer &= ~EntryTypeMask;
        }

        /// <summary>
        /// The TLB's part of a probe (4.11.7.1, page 91).
        /// </summary>
        /// <param name="virtualAddr">
        /// The address probed.
        /// </param>
        /// <param name="context">
        /// The context register; a probe compares it for supervisor pages too.
        /// </param>
        /// <param name="type">
        /// 0 page, 1 segment, 2 region, 3 context, 4 entire.
        /// </param>
        /// <returns>
        /// The PTE in the memory format, with R = 1 and ET = 2, or 0 when no entry matches.
        /// </returns>
        public uint Probe(uint virtualAddr, uint context, int type)
        {
            int entry = Match(virtualAddr, context, anyContextForSupervisor: false);
            if (entry < 0 || (type != TypeEntire && (int)(_pte[entry] & PteLevelMask) != TypeContext - type))
            {
                return 0;
            }
            return (_pte[entry] & ~EntryTypeMask) | PteReferenced | EntryTypePte;
        }

        /// <summary>
        /// A demap (4.11.7.2, page 93).
        /// </summary>
        /// <param name="virtualAddr">
        /// The address.
        /// </param>
        /// <param name="context">
        /// The context register.
        /// </param>
        /// <param name="type">
        /// 0 page, 1 segment, 2 region, 3 context, 4 entire.
        /// </param>
        public void Demap(uint virtualAddr, uint context, int type)
        {
            _entryChanges++;
            NewGeneration();
            for (int i = 0; i < EntryCount; i++)
            {
                if (type == TypeEntire || DemapMatches(i, virtualAddr, context, type))
                {
                    _pte[i] &= ~PteValid;
                    _used[i] = false;
                }
            }
            if (type >= TypeContext)
            {
                DropPointers();
            }
            else if (type != 0 && ((_level2Address ^ virtualAddr) & (type == TypeSegment ? SegmentTagMask : RegionTagMask)) == 0)
            {
                _level2Pointer &= ~EntryTypeMask;
            }
        }

        /// <summary>
        /// A word load from ASI 0x06 (4.11.12).
        /// </summary>
        /// <param name="address">
        /// The address: the entry in bits 17:12, Sel in bits 10:8.
        /// </param>
        /// <param name="value">
        /// What the load gives; the reserved bits are 0.
        /// </param>
        /// <returns>
        /// <c>false</c> for Sel 7, which the manual does not describe.
        /// </returns>
        public bool TryReadDiagnostic(uint address, out uint value)
        {
            int entry = (int)((address >> 12) & (EntryCount - 1));
            switch ((int)((address >> 8) & 7))
            {
                case SelectVirtualAddress:
                    value = _virtualAddress[entry];
                    return true;
                case SelectContext:
                    value = _context[entry];
                    return true;
                case SelectPte:
                    value = _pte[entry];
                    return true;
                case SelectLock:
                    value = _locked[entry] ? 1u : 0u;
                    return true;
                case SelectRootPointer:
                    value = _rootPointer;
                    return true;
                case SelectLevel2Pointer:
                    value = _level2Pointer;
                    return true;
                case SelectLevel2Address:
                    value = _level2Address;
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }

        /// <summary>
        /// A word store to ASI 0x06 (4.11.12).
        /// </summary>
        /// <param name="address">
        /// The address: the entry in bits 17:12, Sel in bits 10:8.
        /// </param>
        /// <param name="value">
        /// The value stored; the reserved bits are not kept.
        /// </param>
        /// <returns>
        /// <c>false</c> for Sel 7, which the manual does not describe.
        /// </returns>
        public bool TryWriteDiagnostic(uint address, uint value)
        {
            _entryChanges++;
            NewGeneration();
            int entry = (int)((address >> 12) & (EntryCount - 1));
            switch ((int)((address >> 8) & 7))
            {
                case SelectVirtualAddress:
                    _virtualAddress[entry] = value & PageTagMask;
                    return true;
                case SelectContext:
                    _context[entry] = value & ContextMask;
                    return true;
                case SelectPte:
                    _pte[entry] = value;
                    return true;
                case SelectLock:
                    _locked[entry] = (value & 1) != 0;
                    return true;
                case SelectRootPointer:
                    _rootPointer = value;
                    return true;
                case SelectLevel2Pointer:
                    _level2Pointer = value;
                    return true;
                case SelectLevel2Address:
                    _level2Address = value & SegmentTagMask;
                    return true;
                default:
                    return false;
            }
        }

        private int Match(uint virtualAddr, uint context, bool anyContextForSupervisor)
        {
            uint[] ptes = _pte;
            for (int i = 0; i < ptes.Length; i++)
            {
                uint pte = ptes[i];
                if ((pte & PteValid) == 0
                    || ((_virtualAddress[i] ^ virtualAddr) & s_tagMaskByLevel[pte & PteLevelMask]) != 0)
                {
                    continue;
                }
                if (_context[i] == (context & ContextMask) || (anyContextForSupervisor && IsSupervisorPage(pte)))
                {
                    return i;
                }
            }
            return -1;
        }

        private bool DemapMatches(int entry, uint virtualAddr, uint context, int type)
        {
            uint pte = _pte[entry];
            bool supervisor = IsSupervisorPage(pte);
            bool sameContext = _context[entry] == (context & ContextMask);
            if (type == TypeContext)
            {
                return !supervisor && sameContext;
            }
            // A page demap takes level 3 entries, a segment demap 2 and 3, a region demap 1 to 3.
            if ((int)(pte & PteLevelMask) < TypeContext - type)
            {
                return false;
            }
            uint mask = type == TypeRegion ? RegionTagMask : type == TypeSegment ? SegmentTagMask : PageTagMask;
            return ((_virtualAddress[entry] ^ virtualAddr) & mask) == 0 && (supervisor || sameContext);
        }

        private static bool IsSupervisorPage(uint pte)
        {
            return ((pte >> 2) & 7) >= FirstSupervisorAccess;
        }

        // Page 88: the first invalid entry, or else the first one that is neither used nor locked.
        private int ChooseVictim()
        {
            for (int i = 0; i < EntryCount; i++)
            {
                if ((_pte[i] & PteValid) == 0)
                {
                    return i;
                }
            }
            for (int i = 0; i < EntryCount; i++)
            {
                if (!_used[i] && !_locked[i])
                {
                    return i;
                }
            }
            // Only reached when each entry not used is locked.
            for (int i = 0; i < EntryCount; i++)
            {
                if (!_locked[i])
                {
                    return i;
                }
            }
            return -1;
        }

        // Page 88: when every used bit is set, all are cleared but the last one set and the locked ones.
        private void MarkUsed(int entry)
        {
            if (_used[entry])
            {
                return;
            }
            _used[entry] = true;
            for (int i = 0; i < EntryCount; i++)
            {
                if (!_used[i])
                {
                    return;
                }
            }
            NewGeneration();
            ReadTranslations?.ForgetTranslations();
            for (int i = 0; i < EntryCount; i++)
            {
                _used[i] = i == entry || _locked[i];
            }
        }

        // Before an entry is written: what the MMU keeps of the entry's old page for reads and fetches ends.
        // An entry for more than one page, the old one or the new one, ends all of it: the pages it gave are
        // not listed anywhere, and a new one can come before the entries of single pages inside it.
        private void ForgetReadsOf(int entry, bool another, int newLevel)
        {
            uint old = _pte[entry];
            if (ReadTranslations == null)
            {
                return;
            }
            if (newLevel != PageLevel || ((old & PteValid) != 0 && (old & PteLevelMask) != PageLevel))
            {
                ReadTranslations.ForgetTranslations();
            }
            else if (another && (old & PteValid) != 0)
            {
                ReadTranslations.ForgetTranslationOfPage(_virtualAddress[entry] >> 12);
            }
        }

        private void NewGeneration()
        {
            Generation++;
            if (DataWindow != null)
            {
                DataWindow.StoresOpen = false;
            }
        }

        // The answer of a search: the entry that maps a page in a context.
        private struct FoundEntry
        {
            public int EntryChanges;
            public uint Page;
            public uint Context;
            public int Entry;
        }
    }
}
