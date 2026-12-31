// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Follows m68kmmu.h of MAME (https://github.com/mamedev/mame) in places,
// Copyright R. Belmont, Hans Ostermeyer, Sven Schnelle, BSD-3-Clause. See THIRD-PARTY-NOTICES.txt.

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The address translation of the 68030: transparent blocks, then the translations that are kept, then the tables.
    /// </summary>
    /// <remarks>
    /// <para>The order is that of figure 9-8 of the MC68030 User's Manual:
    /// https://www.nxp.com/docs/en/reference-manual/MC68030UM.pdf</para>
    /// <para>The search through the tables is <see cref="MmuTableSearch"/>.</para>
    /// <para><b>The translations that are kept</b></para>
    /// The real chip keeps 22 in its address translation cache. Here there are 4096 places, because a search costs far
    /// more than it does in the chip. An entry is the address of the page with these marks in its low bits:
    ///  - writable: the page is not protected and its M bit is set already, so that a write needs no search.
    ///  - protected, modified and fault: what PTEST with level 0 shows.
    ///
    /// The chip gives a bus error on an entry with a fault until it is flushed. Here the tables are searched again
    /// instead, so a program that forgets the flush sees its new tables at once.
    /// </remarks>
    internal static class MmuTranslator
    {
        /// <summary>
        /// The number of translations that are kept. A power of two: the place is found with a mask.
        /// </summary>
        internal const int TlbSize = 4096;

        // No translation gives this tag: a page number has 24 bits at the most.
        private const uint TlbEmpty = 0xFFFFFFFFu;

        // A page of 256 bytes is the smallest there is, so the low 8 bits of an entry are free for these.
        private const uint KeptWritable = 1;
        private const uint KeptProtected = 2;
        private const uint KeptModified = 4;
        private const uint KeptFault = 8;
        private const int SmallestPageBits = 8;

        private const int CpuSpace = 7;

        /// <summary>
        /// Translates an address of the program. The function code is taken from the state, where the access has put it.
        /// </summary>
        /// <remarks>
        /// Not inlined: see the note at the translated accesses in <see cref="MemoryAccess"/>.
        /// </remarks>
        /// <param name="cpu">
        /// The CPU state with the MMU registers.
        /// </param>
        /// <param name="logicalAddr">
        /// The logical address.
        /// </param>
        /// <param name="isRead">
        /// True for a read or an instruction fetch.
        /// </param>
        /// <returns>
        /// The physical address.
        /// </returns>
        /// <exception cref="Cpu68KTrapException">
        /// A bus error: no page, a page for the supervisor only, or a write to a protected page.
        /// </exception>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static uint TranslateAddress(ref CpuState cpu, uint logicalAddr, bool isRead)
        {
            int fc = cpu.FunctionCode;
            if (cpu.MmuEnabled == 0 || IsTransparent(ref cpu, logicalAddr, fc, isRead)) return logicalAddr;

            if (TryKept(ref cpu, logicalAddr, fc, out uint entry, out uint offsetMask)
                && (entry & (isRead ? KeptFault : KeptWritable)) == (isRead ? 0u : KeptWritable))
            {
                return (entry & ~offsetMask) | (logicalAddr & offsetMask);
            }

            return SearchAndKeep(ref cpu, logicalAddr, fc, isRead);
        }

        private static uint SearchAndKeep(ref CpuState cpu, uint logicalAddr, int fc, bool isRead)
        {
            bool found = MmuTableSearch.Search(ref cpu, logicalAddr, fc, isRead ? MmuSearchKind.Read : MmuSearchKind.Write,
                MmuTableSearch.AllLevels, out MmuSearchResult result);
            Keep(ref cpu, logicalAddr, fc, Entry(ref cpu, found, in result));
            if (!found || (!isRead && (result.Status & MmuTableSearch.StatusProtected) != 0))
            {
                throw new Cpu68KTrapException(TrapVector.BusError, cpu.PC, cpu.PPC, logicalAddr, isRead);
            }
            return result.PhysicalAddress;
        }

        // The low bits of the address are marks; whoever uses the entry puts the offset in the page there.
        private static uint Entry(ref CpuState cpu, bool found, in MmuSearchResult result)
        {
            uint page = result.PhysicalAddress & (0xFFFFFFFFu << PageBits(ref cpu));
            if (!found) return page | KeptFault;
            // The search does no protection and no marks for a 68040.
            if (cpu.Is040Plus != 0) return page | KeptWritable;
            bool isProtected = (result.Status & MmuTableSearch.StatusProtected) != 0;
            bool isModified = (result.Status & MmuTableSearch.StatusModified) != 0;
            if (isProtected) page |= KeptProtected;
            if (isModified) page |= KeptModified;
            if (isModified && !isProtected) page |= KeptWritable;
            return page;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PageBits(ref CpuState cpu) => (int)((cpu.TC >> 20) & 0xF);

        // The function code is part of the tag: user and supervisor, program and data can have tables of their own.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint TagOf(uint logicalAddr, int pageBits, int fc) => ((logicalAddr >> pageBits) << 3) | (uint)fc;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint PlaceOf(uint tag) => ((tag >> 3) ^ (tag << 9)) & (TlbSize - 1);

        // The translation that is kept for an address, if there is one. First the one PLOAD brought in: a PMOVEFD to a
        // root pointer leaves that one alone. See CpuState.AtcValid.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryKept(ref CpuState cpu, uint logicalAddr, int fc, out uint entry, out uint offsetMask)
        {
            if (cpu.AtcValid != 0 && cpu.AtcTag == TagOf(logicalAddr, cpu.AtcPsBits, fc))
            {
                entry = cpu.AtcEntry;
                offsetMask = (1u << cpu.AtcPsBits) - 1u;
                return true;
            }

            int pageBits = PageBits(ref cpu);
            offsetMask = (1u << pageBits) - 1u;
            entry = 0;
            uint[]? tags = cpu.MmuTlbTag;
            if (tags == null || pageBits < SmallestPageBits) return false;
            uint tag = TagOf(logicalAddr, pageBits, fc);
            uint place = PlaceOf(tag);
            if (tags[place] != tag) return false;
            entry = cpu.MmuTlbEntry[place];
            return true;
        }

        private static void Keep(ref CpuState cpu, uint logicalAddr, int fc, uint entry)
        {
            int pageBits = PageBits(ref cpu);
            if (pageBits < SmallestPageBits) return;
            if (cpu.MmuTlbTag == null) AllocateTlb(ref cpu);
            uint tag = TagOf(logicalAddr, pageBits, fc);
            uint place = PlaceOf(tag);
            cpu.MmuTlbTag![place] = tag;
            cpu.MmuTlbEntry[place] = entry;

            // The entry PLOAD brought in is looked at first, so it must not be older than this one.
            if (cpu.AtcValid != 0 && cpu.AtcPsBits == pageBits && cpu.AtcTag == tag) cpu.AtcEntry = entry;
        }

        /// <summary>
        /// The physical address <see cref="TranslateAddress"/> would give a read now, for a debugger.
        /// </summary>
        /// <remarks>
        /// The same order as <see cref="TranslateAddress"/>, the translations it has kept included, because the
        /// program uses those until they are flushed. Nothing is kept, nothing is thrown, and the tables are read
        /// without any effect on the machine.
        /// </remarks>
        /// <param name="cpu">
        /// The CPU state with the MMU registers. Not changed.
        /// </param>
        /// <param name="logicalAddr">
        /// The logical address.
        /// </param>
        /// <param name="isProgram">
        /// True for the address of an instruction, false for data. The mode is the one the processor is in.
        /// </param>
        /// <param name="physicalAddr">
        /// The physical address; the logical one with the MMU off.
        /// </param>
        /// <returns>
        /// False when no page maps the address: an access of the program would be a bus error.
        /// </returns>
        internal static bool TryLook(ref CpuState cpu, uint logicalAddr, bool isProgram, out uint physicalAddr)
        {
            int fc = (cpu.SupervisorFlag != 0 ? 4 : 0) | (isProgram ? 2 : 1);
            physicalAddr = logicalAddr;
            if (cpu.MmuEnabled == 0 || IsTransparent(ref cpu, logicalAddr, fc, isRead: true)) return true;
            if (TryKept(ref cpu, logicalAddr, fc, out uint entry, out uint offsetMask) && (entry & KeptFault) == 0)
            {
                physicalAddr = (entry & ~offsetMask) | (logicalAddr & offsetMask);
                return true;
            }

            bool found = MmuTableSearch.Search(ref cpu, logicalAddr, fc, MmuSearchKind.Look, MmuTableSearch.AllLevels, out MmuSearchResult result);
            physicalAddr = found ? result.PhysicalAddress : 0;
            return found;
        }

        // Called the first time a translation is kept after the processor was made: until then there are no arrays.
        private static void AllocateTlb(ref CpuState cpu)
        {
            uint[] tags = new uint[TlbSize];
            System.Array.Fill(tags, TlbEmpty);
            cpu.MmuTlbTag = tags;
            cpu.MmuTlbEntry = new uint[TlbSize];
        }

        /// <summary>
        /// Forgets the translations that are kept, all but the one PLOAD brought in.
        /// </summary>
        /// <remarks>
        /// Needed whenever the tables or the registers that lead to them change: PMOVE to TC, CRP or SRP, PFLUSH and a
        /// reset.
        /// </remarks>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        internal static void FlushTlb(ref CpuState cpu)
        {
            uint[]? tags = cpu.MmuTlbTag;
            if (tags != null) System.Array.Fill(tags, TlbEmpty);
        }

        /// <summary>
        /// PLOAD: searches the tables for an address and keeps what it finds, also through a PMOVEFD to a root pointer.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="fc">
        /// The function code the instruction names.
        /// </param>
        /// <param name="isRead">
        /// False for PLOADW, which sets the M bit as a write does.
        /// </param>
        internal static void PreloadAtc(ref CpuState cpu, uint addr, int fc, bool isRead)
        {
            int pageBits = PageBits(ref cpu);
            if (pageBits < SmallestPageBits) return;
            bool found = MmuTableSearch.Search(ref cpu, addr, fc, isRead ? MmuSearchKind.Read : MmuSearchKind.Write,
                MmuTableSearch.AllLevels, out MmuSearchResult result);
            uint entry = Entry(ref cpu, found, in result);
            Keep(ref cpu, addr, fc, entry);
            cpu.AtcPsBits = pageBits;
            cpu.AtcTag = TagOf(addr, pageBits, fc);
            cpu.AtcEntry = entry;
            cpu.AtcValid = 1;
        }

        /// <summary>
        /// Tells whether an access goes past the tables with its address unchanged.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state with the transparent translation registers.
        /// </param>
        /// <param name="addr">
        /// The logical address.
        /// </param>
        /// <param name="fc">
        /// The function code of the access.
        /// </param>
        /// <param name="isRead">
        /// True for a read.
        /// </param>
        /// <returns>
        /// True when a register takes the access, and for CPU space, which is never translated.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsTransparent(ref CpuState cpu, uint addr, int fc, bool isRead)
        {
            const uint Enable = 0x8000;
            if (cpu.Is040Plus != 0) return IsTransparent040(ref cpu, addr, (fc & 4) != 0);
            if (((cpu.ITT0 | cpu.ITT1) & Enable) == 0) return fc == CpuSpace;
            return fc == CpuSpace || MatchesTT(cpu.ITT0, addr, fc, isRead) || MatchesTT(cpu.ITT1, addr, fc, isRead);
        }

        // TT0 and TT1 of a 68030, figure 9-37. A bit that is set in a mask is not compared.
        private static bool MatchesTT(uint register, uint addr, int fc, bool isRead)
        {
            const uint Enable = 0x8000;
            const uint ReadsOnly = 0x0200;
            const uint ReadsAndWrites = 0x0100;
            if ((register & Enable) == 0) return false;
            if ((register & ReadsAndWrites) == 0 && ((register & ReadsOnly) != 0) != isRead) return false;
            if (((((register >> 4) & 7) ^ (uint)fc) & ~register & 7) != 0) return false;
            return (((addr ^ register) >> 24) & ~(register >> 16) & 0xFF) == 0;
        }

        // ITT0/ITT1 for instructions and DTT0/DTT1 for data; all four are compared for every access.
        private static bool IsTransparent040(ref CpuState cpu, uint addr, bool isSupervisor)
            => MatchesTT040(cpu.ITT0, addr, isSupervisor) || MatchesTT040(cpu.ITT1, addr, isSupervisor)
            || MatchesTT040(cpu.DTT0, addr, isSupervisor) || MatchesTT040(cpu.DTT1, addr, isSupervisor);

        private static bool MatchesTT040(uint ttr, uint addr, bool isSupervisor)
        {
            // Bit 15: enable. Bits 14 and 13: 10 is for the supervisor only.
            if ((ttr & 0x8000) == 0) return false;
            if (((ttr >> 13) & 3) == 2 && !isSupervisor) return false;
            return (((addr ^ ttr) >> 24) & ~(ttr >> 16) & 0xFF) == 0;
        }

        /// <summary>
        /// PTEST of a 68030: fills the MMU status register, as table 9-3 of the MC68030 User's Manual says.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="logicalAddr">
        /// The logical address.
        /// </param>
        /// <param name="fc">
        /// The function code the instruction names.
        /// </param>
        /// <param name="isRead">
        /// True for PTESTR. It only counts for a transparent block.
        /// </param>
        /// <param name="level">
        /// 0 looks at the translations that are kept; 1 to 7 is the number of tables to go through.
        /// </param>
        /// <returns>
        /// The physical address of the last descriptor; 0 when none was read.
        /// </returns>
        internal static uint TestAddress030(ref CpuState cpu, uint logicalAddr, int fc, bool isRead, int level)
        {
            if (level != 0)
            {
                MmuTableSearch.Search(ref cpu, logicalAddr, fc, MmuSearchKind.Test, level, out MmuSearchResult result);
                cpu.MMUSR = result.Status;
                return result.LastDescriptor;
            }

            uint status = 0;
            if (IsTransparent(ref cpu, logicalAddr, fc, isRead)) status = MmuTableSearch.StatusTransparent;
            else if (!TryKept(ref cpu, logicalAddr, fc, out uint entry, out _)) status = MmuTableSearch.StatusInvalid;
            else
            {
                if ((entry & KeptFault) != 0) status |= MmuTableSearch.StatusBusError | MmuTableSearch.StatusInvalid;
                if ((entry & KeptProtected) != 0) status |= MmuTableSearch.StatusProtected;
                if ((entry & KeptModified) != 0) status |= MmuTableSearch.StatusModified;
            }
            cpu.MMUSR = status;
            return 0;
        }

        /// <summary>
        /// PTEST of a 68040: fills its status register, which holds the physical page and other bits than a 68030's.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="logicalAddr">
        /// The logical address.
        /// </param>
        /// <param name="isRead">
        /// True for PTESTR.
        /// </param>
        internal static void TestAddress(ref CpuState cpu, uint logicalAddr, bool isRead)
        {
            const uint PageMask = 0xFFFFF000;
            const uint BusError = 0x0800;
            const uint Transparent = 0x0002;
            const uint Resident = 0x0001;
            int fc = cpu.SupervisorFlag != 0 ? 5 : 1;
            if (IsTransparent(ref cpu, logicalAddr, fc, isRead)) cpu.MMUSR = (logicalAddr & PageMask) | Transparent | Resident;
            else if (cpu.MmuEnabled == 0) cpu.MMUSR = (logicalAddr & PageMask) | Resident;
            else if (MmuTableSearch.Search(ref cpu, logicalAddr, fc, MmuSearchKind.Test, MmuTableSearch.AllLevels, out MmuSearchResult result))
            {
                cpu.MMUSR = (result.PhysicalAddress & PageMask) | Resident;
            }
            else cpu.MMUSR = (logicalAddr & PageMask) | BusError;
        }
    }
}
