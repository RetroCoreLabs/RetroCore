//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The microSPARC-II path from a CPU fetch, load or store in the default address spaces to the
    /// data: the instruction and data cache lookups in front of the MMU and main memory.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// microSPARC-II User's Manual (Sun Microsystems, Rev 1.1, July 1994): chapter 6 (data cache,
    /// pages 125 to 133), chapter 7 (instruction cache, pages 133 to 139), the PCR AC bit (page 81).
    /// <para><b>Both caches</b></para>
    /// Direct mapped, "virtually indexed and virtually tagged" (pages 125 and 133). A tag holds
    /// the virtual address bits above the cache size, an 8-bit context, a 3-bit ACC and a valid
    /// bit; ACC and context are "filled from the TLB" when the line is filled (pages 127 and 135).
    /// A hit needs no translation: "Ld/St instructions which hit in the Cache do not need the
    /// corresponding TLB entry to be present in the TLB" and protection is checked from the tag's
    /// ACC (6.10). So a hit neither loads the TLB nor sets the PTE's R bit (6.13).
    /// <para><b>The context in a hit (DERIVED, no page says it)</b></para>
    /// A line of a user page (ACC 0 to 5) hits only in its own context; a line of a supervisor page
    /// (ACC 6 and 7) hits in every context. That is the TLB's rule (page 75), and the flush
    /// criteria (Table 55, "S or CNTXT") treat the lines the same way. Nothing else works: without
    /// the first a process could read another's memory, and without the second a kernel store made
    /// in another context would miss, go to memory only, and leave the old value valid in the line.
    /// <para><b>A hit the tag's ACC refuses</b></para>
    /// The protection trap is taken (6.10). ASSUMPTION: the SFSR and SFAR then read as after a
    /// refusal in the TLB, so the refusal is taken from the page's PTE.
    /// <para><b>What is not cached</b></para>
    /// 6.11 for data, page 138 for instructions: a page with C = 0; the MMU off with AC = 0;
    /// any ASI but 0x08 to 0x0B; the cache disabled (DE or IE = 0); boot mode; physical spaces
    /// (PA 30:28) 1, 3 to 7 for data and 1 to 7 for instructions; table walks (the MMU reads
    /// memory itself). Space 2, local graphics, "may be cached" for data.
    /// <para><b>Data cache</b></para>
    /// 8 KB, 512 lines of 16 bytes, index VA 12:4, tag VA 31:13. Stores are write-through (6.1,
    /// 6.2): every store goes to memory and a store hit also updates the line. A store miss to a
    /// cacheable page fills the line only for a user store with SA set: "All Supervisor store
    /// misses are done in no-allocate mode" (Table 22, page 81). CONFLICT: 6.1 and the
    /// feature list (page 16) say "write allocate" without the SA condition; the PCR page is the
    /// specific one and has the table, so it is followed. A load miss fills 16 bytes, the requested
    /// doubleword first (Table 44), even word before odd word. "a ST instruction to a
    /// non-cached address in ASI space 0x8, 0x9, 0xA and 0xB, invalidates the corresponding Data
    /// Cache line" because the store "has already updated the Data RAM by the time the
    /// cached/non-cached information is available" (6.11): taken as written, the line the
    /// address indexes. With DE = 0 the cache is disabled and no store touches it.
    /// <para><b>Instruction cache</b></para>
    /// 16 KB, 512 lines of 32 bytes, index VA 13:5, tag VA 31:14. A miss fills 32 bytes in the
    /// order of Table 45: the requested word, the other word of its doubleword, then the following
    /// doublewords, wrapping. Stores never update it; FLUSH clears "the single line which is
    /// addressed by iu_dva[13:5] (only if the tag for the addressed line matches the flush
    /// address)" (page 135).
    /// <para><b>A fault while NF is set</b></para>
    /// Page 81: it is captured in the SFSR and SFAR and the processor is not told. A store is then
    /// dropped. ASSUMPTION: a load gives 0; the manual does not say what it gives.
    /// <para><b>Not documented, so it throws</b></para>
    /// Each of these throws <see cref="NotSupportedException"/> when reached:
    ///  - a cache hit whose tag ACC refuses an access that the page's PTE allows: the ACC was
    ///    changed without the flush the manual asks for (page 137).
    ///  - a fill with the MMU off and AC set: the tag's context is "filled from the TLB", and no
    ///    TLB entry takes part. (The ACC is given: AC accesses use ACC 3, page 82.)
    ///  - a cacheable access to local graphics space: "may be cached" does not say when.
    /// <para><b>Not modelled</b></para>
    /// The write buffer, streaming and the timing: an access completes before the next. Parity on
    /// a fill: the SS5 machine refuses a PCR write that sets PE.
    /// </remarks>
    public sealed class MicroSparc2CachePath
    {
        private readonly MicroSparc2Mmu _mmu;
        private readonly MicroSparc2Caches _caches;
        private readonly PhysicalReader _read;
        private readonly PhysicalReader _readForFill;
        private readonly PhysicalWriter _write;

        private const uint DataTagMask = 0xFFFF_E000u;        // VA 31:13 (Figure 6.1)
        private const uint InstructionTagMask = 0xFFFF_C000u; // VA 31:14 (Figure 7.1)
        private const int TagContextShift = 4;                // context, bits 11:4
        private const int TagAccShift = 1;                    // ACC, bits 3:1
        private const uint TagValid = 1u;
        private const uint PteCacheable = 0x80u;              // C, PTE bit 7
        private const int PteAccShift = 2;                    // ACC, PTE bits 4:2
        private const uint FirstSupervisorAcc = 6u;           // ACC 6 and 7, supervisor pages (page 75)
        private const uint AlternateCacheabilityAcc = 3u;     // "acc = 0x011" (page 82)
        private const int AsiUserInstruction = 0x08;
        private const int AsiSupervisorData = 0x0B;
        private const uint MemorySpaceEnd = 0x1000_0000u;     // PA 30:28 = 0, main memory (Table 15)

        /// <summary>
        /// Reads main memory or a device at a physical address.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, PA 30:0.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <returns>
        /// The data, right-aligned.
        /// </returns>
        public delegate uint PhysicalReader(uint physicalAddress, int sizeBytes);

        /// <summary>
        /// Writes main memory or a device at a physical address.
        /// </summary>
        /// <param name="physicalAddress">
        /// The physical address, PA 30:0.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        public delegate void PhysicalWriter(uint physicalAddress, int sizeBytes, uint value);

        /// <summary>
        /// Creates the path.
        /// </summary>
        /// <param name="mmu">
        /// The MMU: the PCR enables, the context register and the translation behind a miss.
        /// </param>
        /// <param name="caches">
        /// The tag and data arrays, shared with the diagnostic ASIs 0x0C to 0x0F.
        /// </param>
        /// <param name="read">
        /// Physical reads.
        /// </param>
        /// <param name="write">
        /// Physical writes.
        /// </param>
        /// <param name="readForFill">
        /// Physical reads of a line fill: always both words of a doubleword, which memory gives in
        /// one 64-bit cycle (Table 46, page 142). Null when they need no treatment of their own.
        /// </param>
        public MicroSparc2CachePath(MicroSparc2Mmu mmu, MicroSparc2Caches caches, PhysicalReader read, PhysicalWriter write,
                                    PhysicalReader? readForFill = null)
        {
            _mmu = mmu;
            _caches = caches;
            _read = read;
            _readForFill = readForFill ?? read;
            _write = write;
        }

        /// <summary>
        /// Told about every request to main memory the path makes, for the memory fault
        /// registers; null when nothing keeps them.
        /// </summary>
        public MicroSparc2MemoryRequests? Requests { get; set; }

        /// <summary>
        /// A load or an instruction fetch in ASI 0x08 to 0x0B.
        /// </summary>
        /// <param name="virtualAddr">
        /// The address the CPU presents, aligned to <paramref name="sizeBytes"/>.
        /// </param>
        /// <param name="kind">
        /// <see cref="AccessKind.Read"/> or <see cref="AccessKind.InstructionFetch"/>.
        /// </param>
        /// <param name="asi">
        /// The address space identifier.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned; 0 when the access faulted.
        /// </param>
        /// <param name="fault">
        /// Why the access failed, or <see cref="TranslationFault.None"/>.
        /// </param>
        /// <returns>
        /// False when the access faulted in translation.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// One of the cases the manual does not settle (see the remarks on the class).
        /// </exception>
        public bool Read(uint virtualAddr, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            bool fetch = kind == AccessKind.InstructionFetch;
            bool enabled = fetch ? _mmu.InstructionCacheEnabled : _mmu.DataCacheEnabled;
            if (!enabled || !LookupAllowed(asi))
            {
                return ReadUncached(virtualAddr, kind, asi, sizeBytes, out value, out fault);
            }

            uint tagMask = fetch ? InstructionTagMask : DataTagMask;
            uint tag = fetch ? _caches.ReadInstructionTag(virtualAddr) : _caches.ReadDataTag(virtualAddr);
            if (IsHit(tag, virtualAddr, tagMask))
            {
                if (TagRefuses(tag, kind, asi))
                {
                    return RefuseHit(tag, virtualAddr, kind, asi, out value, out fault);
                }
                fault = TranslationFault.None;
                value = Extract(fetch ? _caches.ReadInstructionWord(virtualAddr & ~3u) : _caches.ReadDataWord(virtualAddr & ~3u),
                                virtualAddr, sizeBytes);
                return true;
            }

            if (!_mmu.TranslateWithPte(virtualAddr, kind, asi, out uint pa, out _, out uint pte, out fault))
            {
                value = 0;
                return IsSuppressed(asi, ref fault);
            }
            if (!Cacheable(pa, pte, fetch))
            {
                value = _read(pa, sizeBytes);
                Requests?.UncachedRead(pa, asi, pte, pteKnown: pte != 0, fetch);
                return true;
            }
            if (fetch)
            {
                Requests?.InstructionFill(pa, asi, pte);
                FillInstructionLine(virtualAddr, pa, pte);
                value = Extract(_caches.ReadInstructionWord(virtualAddr & ~3u), virtualAddr, sizeBytes);
            }
            else
            {
                Requests?.DataFill(pa, asi, pte);
                FillDataLine(virtualAddr, pa, pte);
                value = Extract(_caches.ReadDataWord(virtualAddr & ~3u), virtualAddr, sizeBytes);
            }
            return true;
        }

        /// <summary>
        /// A store in ASI 0x08 to 0x0B: written through to memory, and into the data cache by the
        /// rules of 6.1 and 6.11.
        /// </summary>
        /// <param name="virtualAddr">
        /// The address the CPU presents, aligned to <paramref name="sizeBytes"/>.
        /// </param>
        /// <param name="asi">
        /// The address space identifier.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The data, right-aligned.
        /// </param>
        /// <param name="fault">
        /// Why the access failed, or <see cref="TranslationFault.None"/>.
        /// </param>
        /// <returns>
        /// False when the store faulted in translation.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// One of the cases the manual does not settle (see the remarks on the class).
        /// </exception>
        public bool Write(uint virtualAddr, int asi, int sizeBytes, uint value, out TranslationFault fault)
        {
            bool cacheOn = _mmu.DataCacheEnabled && asi >= AsiUserInstruction && asi <= AsiSupervisorData;
            uint tag = cacheOn ? _caches.ReadDataTag(virtualAddr) : 0u;
            bool hit = cacheOn && IsHit(tag, virtualAddr, DataTagMask);

            if (!_mmu.TranslateWithPte(virtualAddr, AccessKind.Write, asi, out uint pa, out _, out uint pte, out fault))
            {
                if (hit)
                {
                    // 6.10: "If a ST instruction creates a Protection violation, the corresponding
                    // Data Cache line is invalidated", because the check comes after the write into
                    // the cache. DERIVED for the other faults: they come from the same translation,
                    // so they are as late, and the line would hold data that never reached memory.
                    _caches.WriteDataTag(virtualAddr, tag & ~TagValid);
                }
                return IsSuppressed(asi, ref fault);
            }

            // Write-through: every store reaches memory (6.2).
            _write(pa, sizeBytes, value);
            Requests?.Store(pa, asi, pte, pteKnown: pte != 0);
            if (!cacheOn)
            {
                return true;
            }
            if (!LookupAllowed(asi) || !Cacheable(pa, pte, fetch: false))
            {
                // 6.11: a store to a non-cached address invalidates the corresponding line.
                _caches.WriteDataTag(virtualAddr, tag & ~TagValid);
                return true;
            }
            if (hit)
            {
                uint word = _caches.ReadDataWord(virtualAddr & ~3u);
                _caches.WriteDataWord(virtualAddr & ~3u, Merge(word, virtualAddr, sizeBytes, value));
                return true;
            }
            // Table 22 (page 81): only a user store miss with SA set allocates; a supervisor store
            // miss, or SA clear, leaves the line as it is. The store is already in memory, so the
            // fill brings it in.
            bool userStore = (asi & 1) == 0;   // ASI 0x0A user data, 0x0B supervisor data
            if (userStore && _mmu.StoreAllocate)
            {
                Requests?.DataFill(pa, asi, pte);
                FillDataLine(virtualAddr, pa, pte);
            }
            return true;
        }

        /// <summary>
        /// Puts a byte the debugger wrote to memory into the lines a load or a fetch at its address
        /// would hit. The caches are tagged by virtual address, so a line filled through another
        /// address of the same memory keeps the old byte, as after a store by the program.
        /// </summary>
        /// <param name="virtualAddr">
        /// The address the debugger wrote to.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void UpdateByteForDebugger(uint virtualAddr, byte value)
        {
            uint word = virtualAddr & ~3u;
            if (IsHit(_caches.ReadDataTag(virtualAddr), virtualAddr, DataTagMask))
            {
                _caches.WriteDataWord(word, Merge(_caches.ReadDataWord(word), virtualAddr, 1, value));
            }
            if (IsHit(_caches.ReadInstructionTag(virtualAddr), virtualAddr, InstructionTagMask))
            {
                _caches.WriteInstructionWord(word, Merge(_caches.ReadInstructionWord(word), virtualAddr, 1, value));
            }
        }

        /// <summary>
        /// Whether an instruction fetch made now would stay off main memory: an instruction cache
        /// hit (which needs no translation), or a fetch from outside physical space 0 whose
        /// translation is in the TLB. No state changes.
        /// </summary>
        /// <param name="virtualAddr">
        /// The fetch address.
        /// </param>
        /// <param name="asi">
        /// 0x08 or 0x09.
        /// </param>
        /// <param name="why">
        /// When false, what the fetch would do.
        /// </param>
        /// <returns>
        /// False when the fetch would fill a line, read memory uncached, walk the tables or fault.
        /// </returns>
        public bool FetchMakesNoMemoryRequest(uint virtualAddr, int asi, out string why)
        {
            why = string.Empty;
            if (_mmu.InstructionCacheEnabled && LookupAllowed(asi)
                && IsHit(_caches.ReadInstructionTag(virtualAddr), virtualAddr, InstructionTagMask))
            {
                return true;
            }
            if (!_mmu.TranslatesWithoutWalk(virtualAddr, AccessKind.InstructionFetch, asi))
            {
                why = $"the fetch at VA 0x{virtualAddr:X8} misses the instruction cache and the TLB, so it walks the tables";
                return false;
            }
            if (!_mmu.TestAddress(virtualAddr, AccessKind.InstructionFetch, asi, out uint pa, out _, out _))
            {
                why = $"the fetch at VA 0x{virtualAddr:X8} would fault";
                return false;
            }
            if (pa < MemorySpaceEnd)
            {
                why = $"the fetch at VA 0x{virtualAddr:X8} misses the instruction cache and reads main memory at PA 0x{pa:X8}";
                return false;
            }
            return true;
        }

        /// <summary>
        /// The FLUSH instruction: clears the valid bit of the instruction cache line at VA 13:5
        /// when its tag matches the flush address (page 135). The data cache is not flushed by it.
        /// </summary>
        /// <param name="flushAddress">
        /// The FLUSH effective address.
        /// </param>
        public void FlushInstruction(uint flushAddress)
        {
            uint tag = _caches.ReadInstructionTag(flushAddress);
            if ((tag & TagValid) != 0 && ((tag ^ flushAddress) & InstructionTagMask) == 0)
            {
                _caches.WriteInstructionTag(flushAddress, tag & ~TagValid);
            }
        }

        // The conditions of 6.11 and page 138 that do not need the translation: the ASI, boot
        // mode, and the MMU off without AC.
        private bool LookupAllowed(int asi)
        {
            return asi >= AsiUserInstruction && asi <= AsiSupervisorData
                && !_mmu.BootMode
                && (_mmu.IsEnabled || _mmu.AlternateCacheability);
        }

        private bool IsHit(uint tag, uint virtualAddr, uint tagMask)
        {
            if ((tag & TagValid) == 0 || ((tag ^ virtualAddr) & tagMask) != 0)
            {
                return false;
            }
            return ((tag >> TagContextShift) & 0xFFu) == (_mmu.ContextNumber & 0xFFu)
                || ((tag >> TagAccShift) & 7u) >= FirstSupervisorAcc;
        }

        private static bool TagRefuses(uint tag, AccessKind kind, int asi)
        {
            uint acc = (tag >> TagAccShift) & 7u;
            return MicroSparc2Mmu.FaultTypeFromPermissions(MicroSparc2Mmu.LowerTagForAccess(acc), MicroSparcMmu.AccessType(kind, asi)) != 0;
        }

        // The protection trap of a hit, with the fault registers as the page's PTE gives them.
        private bool RefuseHit(uint tag, uint virtualAddr, AccessKind kind, int asi, out uint value, out TranslationFault fault)
        {
            value = 0;
            if (_mmu.TranslateWithPte(virtualAddr, kind, asi, out _, out _, out _, out fault))
            {
                throw new NotSupportedException(
                    $"microSPARC-II cache: a {kind} with ASI 0x{asi:X2} at VA 0x{virtualAddr:X8} hits a line with ACC {(tag >> TagAccShift) & 7u}, which refuses it, " +
                    "while the page's PTE allows it; what the chip does then is not given.");
            }
            return IsSuppressed(asi, ref fault);
        }

        // True, with the fault taken away, when NF keeps it from the processor.
        private bool IsSuppressed(int asi, ref TranslationFault fault)
        {
            if (!_mmu.FaultIsSuppressed(asi))
            {
                return false;
            }
            fault = TranslationFault.None;
            return true;
        }

        // The conditions of 6.11 and page 138 that need the translation: C and the physical space.
        private bool Cacheable(uint pa, uint pte, bool fetch)
        {
            if (_mmu.IsEnabled && (pte & PteCacheable) == 0)
            {
                return false;
            }
            uint space = (pa >> 28) & 7u;
            if (space == 0)
            {
                return true;
            }
            if (space == 2 && !fetch)
            {
                throw new NotSupportedException(
                    $"microSPARC-II data cache: a cacheable access to local graphics space, PA 0x{pa:X8}; 6.11 says it \"may be cached\" and not when.");
            }
            return false;
        }

        private bool ReadUncached(uint virtualAddr, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
        {
            if (!_mmu.TranslateWithPte(virtualAddr, kind, asi, out uint pa, out _, out uint pte, out fault))
            {
                value = 0;
                return IsSuppressed(asi, ref fault);
            }
            value = _read(pa, sizeBytes);
            Requests?.UncachedRead(pa, asi, pte, pteKnown: pte != 0, kind == AccessKind.InstructionFetch);
            return true;
        }

        private uint NewTag(uint virtualAddr, uint tagMask, uint pte)
        {
            if (!_mmu.IsEnabled)
            {
                throw new NotSupportedException(
                    $"microSPARC-II cache: a line fill at VA 0x{virtualAddr:X8} with the MMU off and AC set; " +
                    "the tag's context is filled from the TLB (pages 127 and 135) and no TLB entry takes part.");
            }
            uint acc = (pte >> PteAccShift) & 7u;
            return (virtualAddr & tagMask) | ((_mmu.ContextNumber & 0xFFu) << TagContextShift) | (acc << TagAccShift) | TagValid;
        }

        // Table 44: the requested doubleword first, then the other; even word before odd word.
        private void FillDataLine(uint virtualAddr, uint pa, uint pte)
        {
            uint tag = NewTag(virtualAddr, DataTagMask, pte);
            uint lineVa = virtualAddr & ~15u;
            uint linePa = pa & ~15u;
            uint first = (virtualAddr >> 3) & 1u;
            for (uint d = 0; d < 2; d++)
            {
                uint offset = ((first ^ d) << 3);
                _caches.WriteDataWord(lineVa + offset, _readForFill(linePa + offset, 4));
                _caches.WriteDataWord(lineVa + offset + 4, _readForFill(linePa + offset + 4, 4));
            }
            _caches.WriteDataTag(virtualAddr, tag);
        }

        // Table 45: the requested word, the other word of its doubleword, then the following
        // doublewords in order, wrapping round the 32-byte line.
        private void FillInstructionLine(uint virtualAddr, uint pa, uint pte)
        {
            uint tag = NewTag(virtualAddr, InstructionTagMask, pte);
            uint lineVa = virtualAddr & ~31u;
            uint linePa = pa & ~31u;
            uint requested = (virtualAddr >> 2) & 7u;
            uint firstDouble = requested >> 1;
            for (uint d = 0; d < 4; d++)
            {
                uint dw = (firstDouble + d) & 3u;
                uint w0 = d == 0 ? requested : dw << 1;
                uint w1 = w0 ^ 1u;
                _caches.WriteInstructionWord(lineVa + (w0 << 2), _readForFill(linePa + (w0 << 2), 4));
                _caches.WriteInstructionWord(lineVa + (w1 << 2), _readForFill(linePa + (w1 << 2), 4));
            }
            _caches.WriteInstructionTag(virtualAddr, tag);
        }

        // Big endian: byte 0 of the word is bits 31:24.
        private static uint Extract(uint word, uint virtualAddr, int sizeBytes)
        {
            int shift = (4 - sizeBytes - (int)(virtualAddr & 3u)) * 8;
            uint mask = sizeBytes == 4 ? 0xFFFF_FFFFu : (1u << (sizeBytes * 8)) - 1u;
            return (word >> shift) & mask;
        }

        private static uint Merge(uint word, uint virtualAddr, int sizeBytes, uint value)
        {
            int shift = (4 - sizeBytes - (int)(virtualAddr & 3u)) * 8;
            uint mask = sizeBytes == 4 ? 0xFFFF_FFFFu : ((1u << (sizeBytes * 8)) - 1u) << shift;
            return (word & ~mask) | ((value << shift) & mask);
        }
    }
}
