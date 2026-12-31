//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol II chapter "Supervisor-Level ISA": satp, "Sv32",
//   "Sv39", "Virtual Address Translation Process"; Vol II section 2.1.1.6.4 (MPRV).
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// The debugger's view of the Sv32 / Sv39 MMU: <c>mmu.status</c>, <c>mmu.map</c> and
    /// <c>mmu.translate</c>, and memory reads and writes at the addresses the program uses.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything here is inspection only, as <see cref="IMmuInspectable"/> and
    /// <see cref="CpuBase.ReadByteForDebugger"/> require: the page-table walk is
    /// <see cref="PageTranslation.Peek"/>, which sets no A or D bit, fills no TLB slot and raises
    /// no trap.
    /// </para>
    /// <para>
    /// <c>mmu.map</c> lists the translations the hart has cached (its TLB), one 4 KiB page per
    /// line, ordered by virtual address: what the hart remembers, not the whole page table.
    /// <c>mmu.translate</c> walks the page table from satp.
    /// </para>
    /// <para>
    /// The debugger passes 32-bit addresses. Here they are virtual addresses zero-extended to
    /// XLEN, so on Sv39 the upper half of the address space (bit 38 set) cannot be named.
    /// </para>
    /// </remarks>
    public partial class CpuRiscV : IMmuInspectable
    {
        /// <summary>
        /// The MMU's name: "RISC-V Sv39" on RV64, "RISC-V Sv32" on RV32.
        /// </summary>
        public string MmuName => _xlen == Xlen.Rv64 ? "RISC-V Sv39" : "RISC-V Sv32";

        /// <summary>
        /// True while satp selects a paging mode (not Bare). Even then M-mode itself is not
        /// translated; see the "Loads and stores translated" status line.
        /// </summary>
        public bool MmuEnabled => _regs.State.Csrs.PagingMode != 0;

        /// <summary>
        /// satp, its mode and root table, the privilege, whether loads and stores are translated
        /// right now, and how many TLB slots are in use.
        /// </summary>
        /// <returns>
        /// The status lines, in display order.
        /// </returns>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            ref CpuStateRiscV s = ref _regs.State;
            CSRFile csrs = s.Csrs;
            bool sv39 = csrs.PagingMode == CSRFile.SATP_MODE_SV39;
            ulong root = (csrs.Satp & (sv39 ? 0x0000_0FFF_FFFF_FFFFul : 0x003F_FFFFul)) << 12;
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(6);
            lines.Add(new MmuStatusEntry("satp", Hex(csrs.Satp)));
            lines.Add(new MmuStatusEntry("Mode", csrs.PagingMode == 0 ? "Bare" : sv39 ? "Sv39" : "Sv32"));
            lines.Add(new MmuStatusEntry("Root page table", csrs.PagingMode == 0 ? "-" : Hex(root)));
            lines.Add(new MmuStatusEntry("Privilege", PrivName(s.PrivMode)));
            lines.Add(new MmuStatusEntry("Loads and stores translated", TranslatesData(ref s) ? "yes" : "no"));
            lines.Add(new MmuStatusEntry("TLB entries", CountTlb(csrs.Tlb) + " of " + TranslationCache.Slots));
            return lines;
        }

        /// <summary>
        /// The translations in the hart's TLB, one 4 KiB page each, ordered by virtual address.
        /// </summary>
        /// <returns>
        /// The cached pages; empty after SFENCE.VMA or a satp write.
        /// </returns>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
        {
            TranslationCache tlb = _regs.State.Csrs.Tlb;
            List<MmuMappingEntry> map = new List<MmuMappingEntry>(CountTlb(tlb));
            for (int slot = 0; slot < TranslationCache.Slots; slot++)
            {
                if (tlb.Tag[slot] == 0) continue;
                ulong va = (tlb.Tag[slot] - 1) << 12;
                MmuMappingEntry entry = new MmuMappingEntry(va, va + 0xFFF, tlb.Page[slot], "TLB", FlagNames(tlb.Flags[slot]));
                // Insertion by virtual address: at most 256 entries, and no LINQ.
                int at = map.Count;
                while (at > 0 && map[at - 1].LogicalStart > va) at--;
                map.Insert(at, entry);
            }
            return map;
        }

        /// <summary>
        /// Walks the page table for one virtual address, as a load at the current privilege
        /// would, without touching any state.
        /// </summary>
        /// <param name="logicalAddress">
        /// The virtual address.
        /// </param>
        /// <param name="result">
        /// The physical address, the page size as the kind, and the leaf PTE's flags.
        /// </param>
        /// <returns>
        /// True when the address maps to something: always in Bare mode or in M-mode, otherwise
        /// when a valid leaf PTE maps it.
        /// </returns>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
        {
            ref CpuStateRiscV s = ref _regs.State;
            if (!TranslatesData(ref s))
            {
                string why = s.Csrs.PagingMode == 0 ? "satp is Bare: no translation" : "M-mode: no translation";
                result = new MmuTranslationResult(true, logicalAddress, "physical", why);
                return true;
            }
            if (!PageTranslation.Peek(ref s, logicalAddress, out ulong pa, out byte flags, out int level))
            {
                result = new MmuTranslationResult(false, 0, "unmapped", "no valid leaf PTE: an access here is a page fault");
                return false;
            }
            string kind = level == 0 ? "4 KiB page" : level == 1 ? (_xlen == Xlen.Rv64 ? "2 MiB megapage" : "4 MiB megapage") : "1 GiB gigapage";
            result = new MmuTranslationResult(true, pa, kind, "leaf at level " + level + ", " + FlagNames(flags));
            return true;
        }

        /// <summary>
        /// Reads the byte a load would see at <paramref name="address"/> right now: through the
        /// page table when loads are translated, else at that physical address.
        /// </summary>
        /// <param name="address">
        /// The virtual address, zero-extended.
        /// </param>
        /// <returns>
        /// The byte, or <c>0xFF</c> when no page maps the address.
        /// </returns>
        /// <remarks>
        /// A load below M-mode with satp not Bare goes through the page table (Vol II
        /// "Virtual Address Translation Process"); so does a load in M-mode with mstatus.MPRV set
        /// and MPP below M. The walk is <see cref="PageTranslation.Peek"/>: no A or D update, no
        /// TLB fill, no trap.
        /// </remarks>
        public override byte ReadByteForDebugger(uint address)
        {
            // ReadFlags.Debugger: the bus peeks, so a device register is not changed by being looked at.
            return TryDebugPhysical(address, TranslatesData(ref _regs.State), out uint pa) ? Bus.ReadMemory(pa, ReadFlags.Debugger) : (byte)0xFF;
        }

        /// <summary>
        /// Reads the instruction byte a fetch would see at <paramref name="address"/> right now.
        /// </summary>
        /// <param name="address">
        /// The virtual address, zero-extended.
        /// </param>
        /// <returns>
        /// The byte, or <c>0xFF</c> when no page maps the address.
        /// </returns>
        /// <remarks>
        /// Not <see cref="ReadByteForDebugger"/>: mstatus.MPRV changes loads and stores only, a fetch goes by the
        /// hart's own privilege (Vol II "Memory Privilege in mstatus Register").
        /// </remarks>
        public override byte ReadCodeByteForDebugger(uint address)
        {
            ref CpuStateRiscV s = ref _regs.State;
            bool translated = s.Csrs.PagingMode != 0 && s.PrivMode != CpuStateRiscV.PRIV_M;
            return TryDebugPhysical(address, translated, out uint pa) ? Bus.ReadMemory(pa, ReadFlags.Debugger) : (byte)0xFF;
        }

        /// <summary>
        /// Writes one byte where a store would put it right now; dropped when no page maps the
        /// address.
        /// </summary>
        /// <param name="address">
        /// The virtual address, zero-extended.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public override void WriteByteForDebugger(uint address, byte value)
        {
            if (TryDebugPhysical(address, TranslatesData(ref _regs.State), out uint pa)) Bus.WriteMemory(pa, value);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <para>
        /// The address is the virtual one, as in <see cref="ReadByteForDebugger"/>, without the upper 32 bits. Page table
        /// walks are not told.
        /// </para>
        /// <para>
        /// A watched hart runs without the decoded runs and the generated code, one instruction after the other, and every
        /// access goes over the bus. Refused while <see cref="CpuStateRiscV.Translator"/> is set: its accesses go to
        /// another bus. No machine sets one.
        /// </para>
        /// </remarks>
        public override bool WatchLogicalAccesses(MemoryAccessedHandler? handler)
        {
            if (handler != null && _regs.State.Translator != null) return false;
            _dataWatch = handler != null ? new LogicalAccessWatch(this, handler) : null;
            ConnectMemory();
            return true;
        }

        // The ways to memory. While a debugger watches the data, loads and stores go through the object that reports
        // them, and the hart takes one instruction at a time (no runs, no generated code).
        private void ConnectMemory()
        {
            ref CpuStateRiscV s = ref _regs.State;
            s.Bus = Bus;
            s.Csrs.DataWatch = _dataWatch;
            s.DataBus = DataBusFor(_dataWatch != null ? _dataWatch.Report : null);
            s.DirectRam = _dataWatch == null ? _directRam : null;
            s.RamStart = _ramStart;
            s.RamLength = _dataWatch == null ? _ramLength : 0;
            UpdateJitStop();
        }

        // The physical address this virtual address reaches now, through the page table when
        // translated is true; false when unmapped or above the 32-bit physical space.
        private bool TryDebugPhysical(uint address, bool translated, out uint pa)
        {
            ref CpuStateRiscV s = ref _regs.State;
            if (!translated)
            {
                pa = address;
                return true;
            }
            pa = 0;
            if (!PageTranslation.Peek(ref s, address, out ulong physical, out _, out _)) return false;
            if ((physical >> 32) != 0) return false;
            pa = (uint)physical;
            return true;
        }

        // True when loads and stores go through the page table: satp is not Bare and the data
        // privilege (MPP while MPRV is set, else the hart's own) is below M.
        private static bool TranslatesData(ref CpuStateRiscV s)
        {
            CSRFile csrs = s.Csrs;
            if (csrs.PagingMode == 0) return false;
            uint mstatus = csrs.Mstatus;
            byte priv = (mstatus & CSRFile.MSTATUS_MPRV) != 0
                ? (byte)((mstatus & CSRFile.MSTATUS_MPP) >> CSRFile.MSTATUS_MPP_SHIFT)
                : s.PrivMode;
            return priv != CpuStateRiscV.PRIV_M;
        }

        private static int CountTlb(TranslationCache tlb)
        {
            int n = 0;
            for (int slot = 0; slot < TranslationCache.Slots; slot++)
            {
                if (tlb.Tag[slot] != 0) n++;
            }
            return n;
        }

        // "V R W X U G A D", only the bits that are set.
        private static string FlagNames(byte flags)
        {
            const string Names = "VRWXUGAD";
            StringBuilder text = new StringBuilder(16);
            for (int bit = 0; bit < 8; bit++)
            {
                if ((flags & (1 << bit)) == 0) continue;
                if (text.Length > 0) text.Append(' ');
                text.Append(Names[bit]);
            }
            return text.ToString();
        }

        private static string PrivName(byte priv)
        {
            return priv == CpuStateRiscV.PRIV_M ? "M" : priv == CpuStateRiscV.PRIV_S ? "S" : "U";
        }

        private static string Hex(ulong value)
        {
            return "0x" + value.ToString("X", CultureInfo.InvariantCulture);
        }
    }
}
