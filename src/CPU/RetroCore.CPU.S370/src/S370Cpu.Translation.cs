//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// Dynamic address translation: logical to real through the segment and page tables
    /// (GA22-7000-4 "Dynamic Address Translation", pages 57-62).
    /// </summary>
    /// <remarks>
    /// <para><b>When.</b> Translation is on when the PSW is in EC mode and its bit 5 (system
    /// mask bit 0x04) is one, on a CPU with the translation facility.</para>
    /// <para><b>The TLB.</b> Valid translations are kept in the translation-lookaside buffer until
    /// something clears it (S370Cpu.Tlb.cs), so a changed table entry is sure to be seen only after
    /// PURGE TLB, as the manual says (page 63). The walk here is what a lookup that fails uses, and
    /// what finds the exception.</para>
    /// <para><b>Table fetches</b> are real addresses, not subject to protection (page 61). Not
    /// verified yet: whether a table fetch records the reference bit; this core does not record
    /// one.</para>
    /// <para><b>Not the shared IAddressTranslator.</b> RetroCore's shared MMU interface reports a
    /// fault as one of its own fault kinds; the 370 needs three of its own (segment-translation,
    /// page-translation, translation-specification) with different nullify/suppress rules and
    /// a stored address. The walk lives in the CPU for now; moving it behind that interface is
    /// an open plan item.</para>
    /// </remarks>
    public sealed partial class S370Cpu
    {
        /// <summary>Real location 144: zero, then the failing logical address in 145-147.</summary>
        private const uint TranslationExceptionAddress = 144;

        /// <summary>
        /// Gets a value indicating whether storage addresses are translated now.
        /// </summary>
        public bool TranslationActive
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _datInstalled && _regs.State.PswBit12 && (_regs.State.SystemMask & 0x04) != 0;
        }

        /// <summary>
        /// Translate a logical address to a real one by walking the tables, without raising
        /// anything. Used by the access checks and by LRA.
        /// </summary>
        /// <param name="logical">The logical address (24 bits).</param>
        /// <param name="real">The real address on success.</param>
        /// <param name="tableEntry">
        /// The real address of the last table entry fetched (for LRA's condition codes): the
        /// segment-table entry, or the page-table entry once the walk reached the page table.
        /// </param>
        /// <returns>
        /// <see cref="S370ProgramInterruption.None"/>, or the exception: segment translation,
        /// page translation, translation specification, or addressing (a table entry outside
        /// storage).
        /// </returns>
        public S370ProgramInterruption Walk(uint logical, out uint real, out uint tableEntry) =>
            Walk(logical, out real, out tableEntry, out _);

        /// <summary>
        /// The table walk, also saying which rule stopped it, as LOAD REAL ADDRESS reports it.
        /// </summary>
        /// <param name="logical">The logical address (24 bits).</param>
        /// <param name="real">The real address on success.</param>
        /// <param name="tableEntry">
        /// Real address of the segment- or page-table entry used last, or, on a length
        /// violation, of the entry that would have been used.
        /// </param>
        /// <param name="lraCode">
        /// LRA's condition code (GA22-7000-4 page 106): 0 translated, 1 segment entry invalid,
        /// 2 page entry invalid, 3 segment or page table length violation. Meaningless for the
        /// other results.
        /// </param>
        /// <returns>As <see cref="Walk(uint, out uint, out uint)"/>.</returns>
        public S370ProgramInterruption Walk(uint logical, out uint real, out uint tableEntry, out int lraCode) =>
            Walk(logical, out real, out tableEntry, out lraCode, ReadFlags.DataRead);

        // The walk itself. A debugger gives ReadFlags.Debugger: the fetches of the tables then have no effect.
        private S370ProgramInterruption Walk(uint logical, out uint real, out uint tableEntry, out int lraCode, ReadFlags flags)
        {
            real = 0;
            tableEntry = 0;
            lraCode = 0;
            ref CpuStateS370 s = ref _regs.State;
            uint cr0 = s.CR0;

            // Control register 0 bits 8-9 page size, 10 must be zero, 11-12 segment size
            // (page 58). Bit n in IBM numbering is shift 31-n.
            uint ps = (cr0 >> 22) & 3;
            uint ss = (cr0 >> 19) & 3;
            if ((ps != 1 && ps != 2) || ((cr0 >> 21) & 1) != 0 || (ss != 0 && ss != 2))
            {
                return S370ProgramInterruption.TranslationSpecification;
            }

            int pageShift = ps == 1 ? 11 : 12;
            int segmentShift = ss == 0 ? 16 : 20;
            logical &= AddressMask24;

            // Segment index: logical bits 8-15 (64K) or 8-11 (1M). With 64K segments, bits 8-11
            // are compared with the segment-table length (CR1 bits 0-7); with 1M segments every
            // entry is inside a table of minimum length (page 61).
            uint segmentIndex = logical >> segmentShift;
            uint cr1 = s.CR1;
            uint ste = ((cr1 & 0x00FFFFC0u) + (segmentIndex << 2)) & AddressMask24;
            tableEntry = ste;
            if (segmentShift == 16 && (cr1 >> 24) < (segmentIndex >> 4))
            {
                lraCode = 3;
                return S370ProgramInterruption.SegmentTranslation;
            }

            // Table entries are at real addresses: prefixed (GA22-7000-4 page 96).
            uint steAbsolute = RealToAbsolute(ste);
            if (!IsInStorage(steAbsolute, 4)) return S370ProgramInterruption.Addressing;
            uint segmentEntry = _bus.ReadMemory32(steAbsolute, flags);

            // Bit 31 segment invalid; bits 4-7 and 29-30 must be zero in a valid entry (this
            // core checks them, the "normally" case of page 59).
            if ((segmentEntry & 1) != 0)
            {
                lraCode = 1;
                return S370ProgramInterruption.SegmentTranslation;
            }

            if ((segmentEntry & 0x0F000006u) != 0) return S370ProgramInterruption.TranslationSpecification;

            // Page index: the bits between the segment index and the byte index. Its top four
            // bits are compared with the page-table length (entry bits 0-3).
            int pageIndexBits = segmentShift - pageShift;
            uint pageIndex = (logical >> pageShift) & ((1u << pageIndexBits) - 1);
            uint pte = ((segmentEntry & 0x00FFFFF8u) + (pageIndex << 1)) & AddressMask24;
            tableEntry = pte;
            if ((segmentEntry >> 28) < (pageIndex >> (pageIndexBits - 4)))
            {
                lraCode = 3;
                return S370ProgramInterruption.PageTranslation;
            }

            uint pteAbsolute = RealToAbsolute(pte);
            if (!IsInStorage(pteAbsolute, 2)) return S370ProgramInterruption.Addressing;
            uint pageEntry = _bus.ReadMemory16(pteAbsolute, flags);

            // 4K: page address bits 0-11, invalid bit 12, bits 13-14 zero. 2K: page address bits
            // 0-12, invalid bit 13, bit 14 zero. Bit 15 is free for the program (page 60).
            if (pageShift == 12)
            {
                if ((pageEntry & 0x0008) != 0)
                {
                    lraCode = 2;
                    return S370ProgramInterruption.PageTranslation;
                }

                if ((pageEntry & 0x0006) != 0) return S370ProgramInterruption.TranslationSpecification;
                real = ((pageEntry >> 4) << 12) | (logical & 0xFFFu);
            }
            else
            {
                if ((pageEntry & 0x0004) != 0)
                {
                    lraCode = 2;
                    return S370ProgramInterruption.PageTranslation;
                }

                if ((pageEntry & 0x0002) != 0) return S370ProgramInterruption.TranslationSpecification;
                real = ((pageEntry >> 3) << 11) | (logical & 0x7FFu);
            }

            return S370ProgramInterruption.None;
        }

        /// <summary>
        /// The absolute address of a byte the instruction has checked, from the buffer or the
        /// tables (nothing between the check and the use can make it fail).
        /// </summary>
        /// <param name="address">The address; only bits 8-31 count.</param>
        /// <returns>The absolute address.</returns>
        private uint AbsoluteOfChecked(uint address)
        {
            address &= AddressMask24;
            if (TryTranslate(address, out uint absolute)) return absolute;
            if (!TranslationActive) return RealToAbsolute(address);
            throw new InvalidOperationException(
                "S/370 core defect: storage at logical " + address.ToString("X6") + " used without an access check.");
        }

        /// <summary>
        /// The absolute address of a byte of an operand being checked, from the buffer or the tables.
        /// </summary>
        /// <param name="address">The address, 24 bits.</param>
        /// <param name="translated">True with translation on.</param>
        /// <param name="absolute">The absolute address; it may be outside storage.</param>
        /// <returns>What the tables say is wrong, or <see cref="S370ProgramInterruption.None"/>.</returns>
        private S370ProgramInterruption Locate(uint address, bool translated, out uint absolute)
        {
            if (TryTranslate(address, out absolute)) return S370ProgramInterruption.None;
            uint real = address;
            S370ProgramInterruption code = translated ? Walk(address, out real, out _) : S370ProgramInterruption.None;
            absolute = RealToAbsolute(real);
            return code;
        }

        /// <summary>The current page size in bytes (CR0 bits 8-9; 4K when they say 10).</summary>
        private uint PageSize => ((_regs.State.CR0 >> 22) & 3) == 1 ? 2048u : 4096u;

        /// <summary>
        /// Raise a translation exception from an access check: segment- and page-translation
        /// store the logical address at 144-147 and nullify (the old PSW points at the
        /// instruction); translation specification and addressing suppress (pages 78-79).
        /// </summary>
        /// <param name="code">The exception.</param>
        /// <param name="logical">The logical address that failed.</param>
        private void TranslationException(S370ProgramInterruption code, uint logical)
        {
            ref CpuStateS370 s = ref _regs.State;
            if (code == S370ProgramInterruption.SegmentTranslation || code == S370ProgramInterruption.PageTranslation)
            {
                WriteAssigned32(TranslationExceptionAddress, logical & AddressMask24);
                s.InstructionAddress = s.CurrentInstructionAddress;
            }

            ProgramInterruption(code);
        }

        /// <summary>
        /// The access check with translation on: every page the operand touches is translated,
        /// then checked against storage and the keys, before any byte moves. Also used with
        /// translation off and a nonzero prefix, in 4K pieces, since real block 0 and the
        /// prefix block are apart in absolute storage (GA22-7000-4 page 96).
        /// </summary>
        /// <param name="address">Logical address of the first byte.</param>
        /// <param name="length">Bytes, at least 1.</param>
        /// <param name="store">True for a store.</param>
        /// <param name="translated">True when translation is on; false for the prefix-only case.</param>
        /// <returns>False after raising the exception.</returns>
        private bool CheckOperandChunked(uint address, uint length, bool store, bool translated)
        {
            uint pageSize = translated ? PageSize : 4096u;

            // Inside one page, the usual case: the same checks in the same order with one walk
            // (nothing between the passes below can change the tables).
            uint one = address & AddressMask24;
            if (length <= pageSize - (one & (pageSize - 1)))
            {
                S370ProgramInterruption code = Locate(one, translated, out uint block);
                if (code != S370ProgramInterruption.None)
                {
                    TranslationException(code, one);
                    return false;
                }

                if (!IsInStorage(block, length))
                {
                    ProgramInterruption(S370ProgramInterruption.Addressing);
                    return false;
                }

                if (_keys.CheckAndRecord(block, length, _regs.State.ProtectionKey, store)) return true;
                ProgramInterruption(S370ProgramInterruption.Protection);
                return false;
            }

            // Pass 1: translation and addressing for every page, nothing recorded yet.
            uint a = address & AddressMask24;
            uint left = length;
            while (left != 0)
            {
                uint chunk = Math.Min(left, pageSize - (a & (pageSize - 1)));
                S370ProgramInterruption code = Locate(a, translated, out uint absolute);
                if (code != S370ProgramInterruption.None)
                {
                    TranslationException(code, a);
                    return false;
                }

                if (!IsInStorage(absolute, chunk))
                {
                    ProgramInterruption(S370ProgramInterruption.Addressing);
                    return false;
                }

                a = (a + chunk) & AddressMask24;
                left -= chunk;
            }

            // Pass 2: protection on the real blocks, all pages first, then record.
            int key = _regs.State.ProtectionKey;
            for (int pass = 0; pass < 2; pass++)
            {
                a = address & AddressMask24;
                left = length;
                while (left != 0)
                {
                    uint chunk = Math.Min(left, pageSize - (a & (pageSize - 1)));
                    Locate(a, translated, out uint absolute);
                    if (pass == 0 ? !_keys.Check(absolute, chunk, key, store) : !_keys.CheckAndRecord(absolute, chunk, key, store))
                    {
                        ProgramInterruption(S370ProgramInterruption.Protection);
                        return false;
                    }

                    a = (a + chunk) & AddressMask24;
                    left -= chunk;
                }
            }

            return true;
        }
    }
}
