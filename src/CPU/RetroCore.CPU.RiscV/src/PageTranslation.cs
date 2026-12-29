//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol II chapter "Supervisor-Level ISA": "Sv32:
//   Page-Based 32-bit Virtual-Memory Systems" (including "Virtual Address Translation
//   Process"), "Sv39", and "Memory Privilege in sstatus Register" (SUM, MXR).
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// The kind of memory access being translated, which picks the permission and the trap.
    /// </summary>
    internal enum MemoryOperation
    {
        /// <summary>
        /// Instruction fetch: needs X; faults are instruction faults.
        /// </summary>
        Fetch,

        /// <summary>
        /// Load or LR: needs R, or X while mstatus.MXR = 1; faults are load faults.
        /// </summary>
        Load,

        /// <summary>
        /// Store, SC or AMO: needs W; faults are store/AMO faults.
        /// </summary>
        Store,
    }

    /// <summary>
    /// Sv32 and Sv39 address translation: the page-table walk, the permission checks and the
    /// A and D bits, with a <see cref="TranslationCache"/> in front.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One walker for both: Sv32 has two levels of 1024 four-byte PTEs, Sv39 three levels of 512
    /// eight-byte PTEs. Translation applies when satp.MODE is not Bare and the effective
    /// privilege is S or U (loads and stores take MPP while mstatus.MPRV = 1).
    /// </para>
    /// <para>
    /// Choices this hart makes, both allowed by the spec:
    ///  - the A and D bits are set by the hardware, during the walk, when an access needs them and they are clear. The other choice, a page fault, would stop guests such as xv6 that build PTEs without them.
    ///  - page-table reads and the A/D writes are checked against PMP as S-mode accesses; a refusal is an access fault of the original access's kind.
    /// </para>
    /// <para>
    /// This lives with the CPU and not behind <c>IAddressTranslator</c>: that interface takes
    /// 32-bit virtual addresses, and Sv39 addresses are 39 bits wide.
    /// </para>
    /// </remarks>
    internal static class PageTranslation
    {
        /// <summary>
        /// PTE bit V: the entry is valid.
        /// </summary>
        internal const byte PTE_V = 1 << 0;

        /// <summary>
        /// PTE bit R: readable.
        /// </summary>
        internal const byte PTE_R = 1 << 1;

        /// <summary>
        /// PTE bit W: writable.
        /// </summary>
        internal const byte PTE_W = 1 << 2;

        /// <summary>
        /// PTE bit X: executable.
        /// </summary>
        internal const byte PTE_X = 1 << 3;

        /// <summary>
        /// PTE bit U: a user page.
        /// </summary>
        internal const byte PTE_U = 1 << 4;

        /// <summary>
        /// PTE bit G: a global mapping.
        /// </summary>
        internal const byte PTE_G = 1 << 5;

        /// <summary>
        /// PTE bit A: accessed.
        /// </summary>
        internal const byte PTE_A = 1 << 6;

        /// <summary>
        /// PTE bit D: dirty.
        /// </summary>
        internal const byte PTE_D = 1 << 7;

        private const int PageShift = 12;
        private const ulong PageOffset = 0xFFF;

        // satp PPN fields: bits 21:0 on RV32, bits 43:0 on RV64.
        private const ulong SatpPpn32 = 0x003F_FFFFul;
        private const ulong SatpPpn64 = 0x0000_0FFF_FFFF_FFFFul;

        /// <summary>
        /// Translates a virtual address, raising the trap when the access is refused.
        /// </summary>
        /// <param name="cpu">
        /// Hart state.
        /// </param>
        /// <param name="va">
        /// Virtual address, XLEN wide.
        /// </param>
        /// <param name="op">
        /// What kind of access it is.
        /// </param>
        /// <param name="priv">
        /// Effective privilege of the access: S or U.
        /// </param>
        /// <param name="pa">
        /// The physical address, when the translation succeeds.
        /// </param>
        /// <returns>
        /// True on success; false when a page fault or an access fault is now pending.
        /// </returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Translate(ref CpuStateRiscV cpu, ulong va, MemoryOperation op, byte priv, out ulong pa)
        {
            CSRFile csrs = cpu.Csrs;
            TranslationCache tlb = csrs.Tlb;
            ulong vpn = va >> PageShift;
            int slot = (int)(vpn & TranslationCache.SlotMask);
            if (tlb.Tag[slot] == vpn + 1)
            {
                byte flags = tlb.Flags[slot];
                // A cached entry always has A set; a store also needs D, else the walk sets it.
                if (Allowed(csrs, flags, op, priv) && (op != MemoryOperation.Store || (flags & PTE_D) != 0))
                {
                    pa = tlb.Page[slot] | (va & PageOffset);
                    return true;
                }
            }
            return Walk(ref cpu, va, op, priv, out pa);
        }

        /// <summary>
        /// The 4 KiB physical page a fetch at <paramref name="va"/> would use, when the cache
        /// already holds its translation and the leaf lets <paramref name="priv"/> execute it:
        /// the hit path of <see cref="Translate"/> for a fetch, with nothing else done. No walk,
        /// no trap, no A/D update, no cache fill.
        /// </summary>
        /// <param name="csrs">
        /// The hart's CSRs (the cache and mstatus).
        /// </param>
        /// <param name="va">
        /// Virtual address of the fetch.
        /// </param>
        /// <param name="priv">
        /// Privilege of the fetch: S or U.
        /// </param>
        /// <param name="page">
        /// Physical address of the page, when found.
        /// </param>
        /// <returns>
        /// True when <see cref="Translate"/> would answer from the cache with this page; false
        /// when it would walk the page tables.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool CachedFetchPage(CSRFile csrs, ulong va, byte priv, out ulong page)
        {
            TranslationCache tlb = csrs.Tlb;
            ulong vpn = va >> PageShift;
            int slot = (int)(vpn & TranslationCache.SlotMask);
            page = tlb.Page[slot];
            return tlb.Tag[slot] == vpn + 1 && Allowed(csrs, tlb.Flags[slot], MemoryOperation.Fetch, priv);
        }

        /// <summary>
        /// Translates a virtual address for the debugger: no trap, no A/D update, no cache fill.
        /// </summary>
        /// <param name="cpu">
        /// Hart state.
        /// </param>
        /// <param name="va">
        /// Virtual address.
        /// </param>
        /// <param name="pa">
        /// The physical address when a valid leaf maps it.
        /// </param>
        /// <param name="flags">
        /// The leaf PTE's low eight bits (V, R, W, X, U, G, A, D).
        /// </param>
        /// <param name="level">
        /// The level the leaf was found at: 0 for a 4 KiB page, 1 for a 2 MiB (Sv39) or 4 MiB
        /// (Sv32) megapage, 2 for a 1 GiB gigapage (Sv39).
        /// </param>
        /// <returns>
        /// True when a valid leaf maps <paramref name="va"/>.
        /// </returns>
        internal static bool Peek(ref CpuStateRiscV cpu, ulong va, out ulong pa, out byte flags, out int level)
        {
            pa = 0;
            flags = 0;
            level = -1;
            CSRFile csrs = cpu.Csrs;
            bool sv39 = csrs.PagingMode == CSRFile.SATP_MODE_SV39;
            if (sv39 && (ulong)((long)va << 25 >> 25) != va) return false;
            int levels = sv39 ? 3 : 2;
            int vpnBits = sv39 ? 9 : 10;
            int pteSize = sv39 ? 8 : 4;
            ulong table = (csrs.Satp & (sv39 ? SatpPpn64 : SatpPpn32)) << PageShift;
            for (int step = levels - 1; step >= 0; step--)
            {
                ulong pteAddr = table + ((va >> (PageShift + step * vpnBits)) & ((1ul << vpnBits) - 1)) * (ulong)pteSize;
                if (((pteAddr + (ulong)(pteSize - 1)) >> 32) != 0) return false;
                // A look also here: a wrong satp can point at a chip.
                ulong pte = cpu.Bus.ReadMemory32((uint)pteAddr, ReadFlags.Debugger);
                if (sv39) pte |= (ulong)cpu.Bus.ReadMemory32((uint)pteAddr + 4, ReadFlags.Debugger) << 32;
                if ((pte & PTE_V) == 0 || (pte & (PTE_R | PTE_W)) == PTE_W) return false;
                ulong ppn = sv39 ? (pte >> 10) & 0xFFF_FFFF_FFFFul : pte >> 10;
                if ((pte & (PTE_R | PTE_X)) == 0)
                {
                    table = ppn << PageShift;
                    continue;
                }
                ulong pages = (1ul << (step * vpnBits)) - 1;
                pa = (((ppn & ~pages) | ((va >> PageShift) & pages)) << PageShift) | (va & PageOffset);
                flags = (byte)pte;
                level = step;
                return true;
            }
            return false;
        }

        // The page-table walk of Vol II "Virtual Address Translation Process", steps 1 to 10.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Walk(ref CpuStateRiscV cpu, ulong va, MemoryOperation op, byte priv, out ulong pa)
        {
            pa = 0;
            CSRFile csrs = cpu.Csrs;
            bool sv39 = csrs.PagingMode == CSRFile.SATP_MODE_SV39;

            // Sv39: bits 63:39 must all equal bit 38.
            if (sv39 && (ulong)((long)va << 25 >> 25) != va) return PageFault(ref cpu, op, va);

            int levels = sv39 ? 3 : 2;
            int vpnBits = sv39 ? 9 : 10;
            int pteSize = sv39 ? 8 : 4;
            ulong table = (csrs.Satp & (sv39 ? SatpPpn64 : SatpPpn32)) << PageShift;
            for (int level = levels - 1; level >= 0; level--)
            {
                ulong pteAddr = table + ((va >> (PageShift + level * vpnBits)) & ((1ul << vpnBits) - 1)) * (ulong)pteSize;
                if (!ReadPte(ref cpu, pteAddr, pteSize, out ulong pte)) return AccessFault(ref cpu, op, va);

                // Invalid, the reserved W-without-R, or reserved bits 63:54 (Svnapot and Svpbmt are not implemented).
                if ((pte & PTE_V) == 0 || (pte & (PTE_R | PTE_W)) == PTE_W || (sv39 && (pte >> 54) != 0))
                    return PageFault(ref cpu, op, va);

                ulong ppn = sv39 ? (pte >> 10) & 0xFFF_FFFF_FFFFul : pte >> 10;
                if ((pte & (PTE_R | PTE_X)) == 0)
                {
                    // A pointer to the next level. D, A and U are reserved in a non-leaf PTE.
                    if ((pte & (PTE_D | PTE_A | PTE_U)) != 0) return PageFault(ref cpu, op, va);
                    table = ppn << PageShift;
                    continue;
                }

                // A leaf. Permissions, then a superpage must be aligned to its size.
                if (!Allowed(csrs, (byte)pte, op, priv)) return PageFault(ref cpu, op, va);
                ulong pages = (1ul << (level * vpnBits)) - 1;
                if ((ppn & pages) != 0) return PageFault(ref cpu, op, va);

                // A, and D for a store, set by the hardware while menvcfg.ADUE is set (Svadu).
                // With ADUE clear the hart behaves as Svade: a missing bit is a page fault.
                ulong needed = PTE_A | (op == MemoryOperation.Store ? (ulong)PTE_D : 0);
                if ((pte & needed) != needed)
                {
                    if ((csrs.Menvcfg & CSRFile.MENVCFG_ADUE) == 0) return PageFault(ref cpu, op, va);
                    pte |= needed;
                    if (!WritePte(ref cpu, pteAddr, pteSize, pte)) return AccessFault(ref cpu, op, va);
                }

                // The 4 KiB page that holds va; a superpage is cached one 4 KiB page at a time,
                // and the cache remembers the superpage so a one-address fence can find it.
                ulong page = ((ppn & ~pages) | ((va >> PageShift) & pages)) << PageShift;
                csrs.Tlb.Fill(va >> PageShift, page, (byte)pte, level * vpnBits);
                pa = page | (va & PageOffset);
                return true;
            }
            // The last level held a pointer.
            return PageFault(ref cpu, op, va);
        }

        // The permission check of step 6, with SUM and MXR.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Allowed(CSRFile csrs, byte flags, MemoryOperation op, byte priv)
        {
            uint mstatus = csrs.Mstatus;
            if ((flags & PTE_U) != 0)
            {
                // S-mode never runs U pages, and loads and stores them only with SUM.
                if (priv == CpuStateRiscV.PRIV_S && (op == MemoryOperation.Fetch || (mstatus & CSRFile.MSTATUS_SUM) == 0)) return false;
            }
            else if (priv == CpuStateRiscV.PRIV_U)
            {
                return false;
            }
            return op switch
            {
                MemoryOperation.Fetch => (flags & PTE_X) != 0,
                MemoryOperation.Load => (flags & PTE_R) != 0 || ((mstatus & CSRFile.MSTATUS_MXR) != 0 && (flags & PTE_X) != 0),
                _ => (flags & PTE_W) != 0,
            };
        }

        // Reads a PTE as an S-mode load: a PTE outside the 32-bit physical space, one PMP
        // refuses, or one nothing answers at, is an access fault.
        private static bool ReadPte(ref CpuStateRiscV cpu, ulong address, int size, out ulong pte)
        {
            pte = 0;
            if (((address + (ulong)(size - 1)) >> 32) != 0) return false;
            uint pa = (uint)address;
            if (!cpu.Csrs.PmpAllows(pa, size, CpuStateRiscV.PRIV_S, CSRFile.PMP_R)) return false;
            cpu.NoMemory = 0;
            cpu.LeftRam = 1;
            pte = cpu.Bus.ReadMemory32(pa);
            if (size == 8) pte |= (ulong)cpu.Bus.ReadMemory32(pa + 4) << 32;
            return cpu.NoMemory == 0;
        }

        // Writes a PTE back after setting A or D, as an S-mode store. PMP refusing it, or
        // nothing answering, is an access fault.
        private static bool WritePte(ref CpuStateRiscV cpu, ulong address, int size, ulong pte)
        {
            uint pa = (uint)address;
            if (!cpu.Csrs.PmpAllows(pa, size, CpuStateRiscV.PRIV_S, CSRFile.PMP_W)) return false;
            cpu.NoMemory = 0;
            cpu.LeftRam = 1;
            cpu.Bus.WriteMemory32(pa, (uint)pte);
            if (size == 8) cpu.Bus.WriteMemory32(pa + 4, (uint)(pte >> 32));
            return cpu.NoMemory == 0;
        }

        private static bool PageFault(ref CpuStateRiscV cpu, MemoryOperation op, ulong va)
        {
            ExceptionCause cause = op switch
            {
                MemoryOperation.Fetch => ExceptionCause.InstructionPageFault,
                MemoryOperation.Load => ExceptionCause.LoadPageFault,
                _ => ExceptionCause.StorePageFault,
            };
            TrapHandling.RaiseException(ref cpu, cause, va);
            return false;
        }

        private static bool AccessFault(ref CpuStateRiscV cpu, MemoryOperation op, ulong va)
        {
            ExceptionCause cause = op switch
            {
                MemoryOperation.Fetch => ExceptionCause.InstructionAccessFault,
                MemoryOperation.Load => ExceptionCause.LoadAccessFault,
                _ => ExceptionCause.StoreAccessFault,
            };
            TrapHandling.RaiseException(ref cpu, cause, va);
            return false;
        }

    }

    /// <summary>
    /// A direct-mapped cache of leaf translations, one 4 KiB page per slot.
    /// </summary>
    /// <remarks>
    /// The permissions are checked again on every hit, so SUM, MXR and privilege changes need
    /// no flush. SFENCE.VMA and every satp write empty the whole cache: more than the spec
    /// asks, which is always allowed.
    /// </remarks>
    internal sealed class TranslationCache
    {
        /// <summary>
        /// Virtual page number plus one per slot; 0 marks an empty slot.
        /// </summary>
        public readonly ulong[] Tag = new ulong[Slots];

        /// <summary>
        /// Physical address of the 4 KiB page per slot.
        /// </summary>
        public readonly ulong[] Page = new ulong[Slots];

        /// <summary>
        /// The leaf PTE's low eight bits per slot.
        /// </summary>
        public readonly byte[] Flags = new byte[Slots];

        /// <summary>
        /// Virtual page number plus one of the page the last instruction was fetched from
        /// through the page tables, at <see cref="FetchPriv"/>; 0 when there is none.
        /// </summary>
        /// <remarks>
        /// A fetch from that page at that privilege needs no translation and no PMP check:
        /// its translation came from this cache (a fetch's permission depends only on the
        /// leaf's U and X bits and the privilege), and PMP was found to give the whole page
        /// execute permission. <see cref="Flush"/> forgets it with the translations, and
        /// <see cref="ForgetFetchPage"/> when PMP changes.
        /// </remarks>
        public ulong FetchTag;

        /// <summary>
        /// Physical address of the fetch page.
        /// </summary>
        public ulong FetchPage;

        /// <summary>
        /// The privilege the fetch page was checked at.
        /// </summary>
        public byte FetchPriv;

        /// <summary>
        /// The superpages with a piece in the cache: the virtual page number shifted right by
        /// <see cref="_superpageShift"/>, per superpage.
        /// </summary>
        private readonly ulong[] _superpageBase = new ulong[SuperpageRegions];

        /// <summary>
        /// Per remembered superpage, how many bits of the virtual page number lie inside it.
        /// </summary>
        private readonly int[] _superpageShift = new int[SuperpageRegions];

        /// <summary>
        /// How many superpages are remembered; <see cref="SuperpageRegions"/> + 1 once the cache
        /// has lost count.
        /// </summary>
        private int _superpageCount;

        /// <summary>
        /// The JIT's inline page tables while the JIT is on, else null. Their entries come from
        /// translations this cache holds, so they forget what it forgets: one page with it, or
        /// everything when it is flushed or PMP changes.
        /// </summary>
        internal JitMemoryTables? Jit;

        /// <summary>
        /// Number of slots.
        /// </summary>
        public const int Slots = 256;

        /// <summary>
        /// How many superpages the cache keeps track of; one more and any one-address fence
        /// empties the whole cache until the next full flush.
        /// </summary>
        public const int SuperpageRegions = 16;

        /// <summary>
        /// Mask that picks a slot from a virtual page number.
        /// </summary>
        public const ulong SlotMask = Slots - 1;

        /// <summary>
        /// Stores one translation.
        /// </summary>
        /// <param name="vpn">
        /// Virtual page number.
        /// </param>
        /// <param name="page">
        /// Physical address of the page.
        /// </param>
        /// <param name="flags">
        /// The leaf PTE's low eight bits.
        /// </param>
        /// <param name="regionShift">
        /// For a superpage, how many bits of the virtual page number lie inside it (9 or 18 on
        /// Sv39, 10 on Sv32); 0 for a 4 KiB page.
        /// </param>
        public void Fill(ulong vpn, ulong page, byte flags, int regionShift)
        {
            int slot = (int)(vpn & SlotMask);
            Tag[slot] = vpn + 1;
            Page[slot] = page;
            Flags[slot] = flags;
            if (regionShift != 0)
            {
                NoteSuperpage(vpn >> regionShift, regionShift);
            }
        }

        /// <summary>
        /// Empties every slot, and forgets the fetch page and the superpages.
        /// </summary>
        public void Flush()
        {
            Array.Clear(Tag);
            FetchTag = 0;
            _superpageCount = 0;
            Jit?.ForgetAll();
        }

        /// <summary>
        /// Forgets the translations that come from the leaf PTE mapping one virtual page: what
        /// SFENCE.VMA with rs1 naming an address asks for (Vol II, "Supervisor Memory-Management
        /// Fence Instruction").
        /// </summary>
        /// <param name="vpn">
        /// Virtual page number of the address in rs1, formed as a load or store forms its own.
        /// </param>
        /// <remarks>
        /// A 4 KiB leaf is cached in one slot, which is emptied; only its low bits pick the slot,
        /// so the slot is emptied whatever page it now holds. A superpage leaf is cached as many
        /// 4 KiB pieces at other addresses, all from that one PTE, so when the address lies in a
        /// superpage the cache holds, or the cache has lost count of its superpages, the whole
        /// cache is emptied. Emptying more than asked is always allowed. Measured 2026-10-30 on
        /// the first 2 billion instructions of the Debian desktop boot: 91,286 fences named an
        /// address and 29 did not, and each used to empty the whole cache.
        /// </remarks>
        public void FlushPage(ulong vpn)
        {
            int count = _superpageCount;
            if (count > SuperpageRegions)
            {
                Flush();
                return;
            }
            for (int i = 0; i < count; i++)
            {
                if ((vpn >> _superpageShift[i]) == _superpageBase[i])
                {
                    Flush();
                    return;
                }
            }
            Tag[(int)(vpn & SlotMask)] = 0;
            FetchTag = 0;
            Jit?.Forget(vpn);
        }

        /// <summary>
        /// Forgets the fetch page, for a change that can alter its answer without flushing
        /// the translations (a PMP write). The JIT's page tables were filled under the old PMP
        /// too, so they are emptied.
        /// </summary>
        public void ForgetFetchPage()
        {
            FetchTag = 0;
            Jit?.ForgetAll();
        }

        // Remembers a superpage that has a piece in the cache, once. Runs only on a page walk.
        private void NoteSuperpage(ulong regionBase, int regionShift)
        {
            int count = _superpageCount;
            if (count > SuperpageRegions) return;
            for (int i = 0; i < count; i++)
            {
                if (_superpageBase[i] == regionBase && _superpageShift[i] == regionShift) return;
            }
            if (count == SuperpageRegions)
            {
                // Lost count: from now on a one-address fence empties everything.
                _superpageCount = SuperpageRegions + 1;
                return;
            }
            _superpageBase[count] = regionBase;
            _superpageShift[count] = regionShift;
            _superpageCount = count + 1;
        }
    }
}
