//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// Helper methods for exposing page table state to diagnostic UI windows.
    /// The ND-100 MMS stores page tables in internal shadow RAM that is only
    /// accessible in Ring 3 (system mode). These methods provide read-only
    /// access to the page table state for UI viewers and WASM entry points.
    /// </summary>
    public partial class CpuND100
    {
        /// <summary>
        /// Data structure holding decoded page table entry information
        /// for display in diagnostic UI windows.
        /// </summary>
        public struct PageTableEntryData
        {
            /// <summary>Entry index within the page table (VPN 0-63)</summary>
            public int Index;

            /// <summary>Full 32-bit page table entry as stored in MMS</summary>
            public uint FullEntry;

            /// <summary>Upper 16 bits: protection/status word</summary>
            public ushort ProtectionWord;

            /// <summary>Lower 16 bits: physical page number word</summary>
            public ushort PhysicalPageWord;

            /// <summary>Write Protect Memory - bit 15 of protection word</summary>
            public bool WriteProtect;

            /// <summary>Read Protect Memory - bit 14 of protection word</summary>
            public bool ReadProtect;

            /// <summary>Fetch Protect Memory - bit 13 of protection word</summary>
            public bool FetchProtect;

            /// <summary>Written In Page - bit 12 of protection word</summary>
            public bool WrittenInPage;

            /// <summary>Page Used - bit 11 of protection word</summary>
            public bool PageUsed;

            /// <summary>Ring number (0-3) - bits 9-10 of protection word</summary>
            public int Ring;

            /// <summary>Physical page number (9-bit normal, 14-bit extended)</summary>
            public int PhysicalPage;

            /// <summary>Physical address base = PhysicalPage * 1024 (1KW per page)</summary>
            public uint PhysicalAddressBase;
        }

        /// <summary>
        /// Get the number of page tables available.
        /// MMS1 = 4, MMS2 = 16.
        /// </summary>
        public int PageTableCount => mmsType == MMSType.MMS2 ? 16 : 4;

        /// <summary>
        /// Whether extended paging mode (SEXI) is active.
        /// In SEXI mode, page table entries are 32-bit (2 words) and support 14-bit physical pages.
        /// </summary>
        public bool IsSEXIMode => regs.SEXI;

        /// <summary>
        /// Whether paging is enabled (PONI flag).
        /// </summary>
        public bool IsPagingEnabled => regs.PONI;

        /// <summary>
        /// Get the MMS type (MMS1=4 page tables, MMS2=16 page tables).
        /// </summary>
        public MMSType CurrentMMSType => mmsType;

        /// <summary>
        /// Get a decoded page table entry for a specific page table and VPN.
        /// Used by diagnostic UI windows to inspect MMS state.
        /// </summary>
        /// <param name="pageTable">Page table number (0-3 for MMS1, 0-15 for MMS2)</param>
        /// <param name="vpn">Virtual Page Number (0-63)</param>
        /// <returns>Decoded page table entry data</returns>
        public PageTableEntryData GetPageTableEntryForViewer(int pageTable, int vpn)
        {
            var result = new PageTableEntryData();
            result.Index = vpn;

            int maxPT = PageTableCount;
            if (pageTable < 0 || pageTable >= maxPT || vpn < 0 || vpn >= 64)
                return result;

            PageTableMode ptm;
            if (mmsType == MMSType.MMS2 && regs.SEXI)
                ptm = PageTableMode.Sixteen;
            else
                ptm = PageTableMode.Four;

            uint pte = regs.pagingTables.GetPageTableEntry((uint)pageTable, (uint)vpn, regs.SEXI, ptm);
            result.FullEntry = pte;

            if (regs.SEXI)
            {
                // Extended mode: upper 16 bits = protection, lower 16 bits = physical page
                result.ProtectionWord = (ushort)(pte >> 16);
                result.PhysicalPageWord = (ushort)(pte & 0xFFFF);
                result.PhysicalPage = (int)(pte & 0x3FFF); // 14-bit physical page number
            }
            else
            {
                // Normal mode: packed into 16 bits
                // Bits 15-9: protection, Bits 8-0: physical page
                ushort packed = (ushort)((pte >> 16 & 0xFE00) | (pte & 0x01FF));
                result.ProtectionWord = (ushort)(pte >> 16);
                result.PhysicalPageWord = (ushort)(pte & 0xFFFF);
                result.PhysicalPage = (int)(pte & 0x01FF); // 9-bit physical page number
            }

            // Decode protection bits from the upper 16 bits
            ushort prot = result.ProtectionWord;
            result.WriteProtect = (prot & (1 << 15)) != 0;
            result.ReadProtect = (prot & (1 << 14)) != 0;
            result.FetchProtect = (prot & (1 << 13)) != 0;
            result.WrittenInPage = (prot & (1 << 12)) != 0;
            result.PageUsed = (prot & (1 << 11)) != 0;
            result.Ring = (prot >> 9) & 0x03;

            // Physical address = physical page * 1024 words (1KW per page)
            result.PhysicalAddressBase = (uint)result.PhysicalPage * 1024;

            return result;
        }

        /// <summary>
        /// Get all 64 page table entries for a specific page table.
        /// Used by diagnostic UI windows.
        /// </summary>
        /// <param name="pageTable">Page table number (0-3 for MMS1, 0-15 for MMS2)</param>
        /// <returns>Array of 64 decoded page table entries</returns>
        public PageTableEntryData[] GetAllPageTableEntries(int pageTable)
        {
            var entries = new PageTableEntryData[64];
            for (int vpn = 0; vpn < 64; vpn++)
            {
                entries[vpn] = GetPageTableEntryForViewer(pageTable, vpn);
            }
            return entries;
        }

        /// <summary>
        /// Get the PCR (Paging Control Register) for a specific program level.
        /// Used by diagnostic UI windows.
        /// </summary>
        /// <param name="level">Program level (0-15)</param>
        /// <returns>PCR value</returns>
        public ushort GetPCRForLevel(int level)
        {
            if (level < 0 || level >= 16) return 0;
            return regs.PCR[level];
        }

        /// <summary>
        /// Get the current program interrupt level (PIL).
        /// </summary>
        public int CurrentPIL => regs.PIL;

        /// <summary>
        /// Get SINTRAN PIT name for a page table number.
        /// Returns empty string if not a known SINTRAN PIT.
        /// </summary>
        public static string GetSintranPITName(int pageTable)
        {
            switch (pageTable)
            {
                case 0: return "PIT#0 (Identity)";
                case 3: return "FUPIT#3";
                case 4: return "FPIT#4";
                case 5: return "5PIT#5";
                case 6: return "XPIT#6";
                case 7: return "DPIT#7 (Data)";
                case 8: return "RPIT#10";
                case 9: return "SPIT#11";
                case 10: return "MPIT#12 (Monitor)";
                case 13: return "IPIT#15";
                case 15: return "PIT#17 (Alt)";
                default: return $"PIT#{System.Convert.ToString(pageTable, 8)}";
            }
        }

        // ═══════════════════════════════════════════════════════════════════
        // ADDRESS TRANSLATION AND PHYSICAL MEMORY ACCESS
        // For diagnostic UI windows that need to read SINTRAN structures
        // by translating through a specific PIT and then reading physical memory.
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Translate a 16-bit logical address through a specific page table to a 24-bit physical address.
        /// This emulates what the hardware does when accessing data through a specific PIT.
        /// </summary>
        /// <param name="pageTable">Page table number (e.g., 7 for DPIT)</param>
        /// <param name="logicalAddress">16-bit logical address</param>
        /// <returns>Physical word address, or -1 if the page is unmapped</returns>
        public int TranslateViaPageTable(int pageTable, int logicalAddress)
        {
            int vpn = (logicalAddress >> 10) & 0x3F;  // upper 6 bits = Virtual Page Number
            int dip = logicalAddress & 0x3FF;           // lower 10 bits = Displacement In Page

            var pte = GetPageTableEntryForViewer(pageTable, vpn);
            if (pte.FullEntry == 0)
                return -1;

            return (pte.PhysicalPage << 10) | dip;
        }

        /// <summary>
        /// Read a 16-bit word from physical memory at a 24-bit address.
        /// Safe wrapper for diagnostic use — returns null if address is invalid or memory is not available.
        /// </summary>
        /// <param name="physicalAddress">24-bit physical word address</param>
        /// <returns>Word value, or null if unreadable</returns>
        public ushort? ReadPhysicalWordSafe(uint physicalAddress)
        {
            if (Bus == null)
                return null;
            if (physicalAddress > 0xFFFFFF)
                return null;

            try
            {
                return (ushort)Bus.ReadMemory16(physicalAddress << 1, RetroCore.Abstractions.Memory.ReadFlags.Debugger);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Read a word from logical address space using a specific page table for translation,
        /// then reading the physical memory at the translated address.
        /// This is how SINTRAN kernel data structures are accessed via DPIT.
        /// </summary>
        /// <param name="pageTable">Page table number (e.g., 7 for DPIT)</param>
        /// <param name="logicalAddress">16-bit logical address</param>
        /// <returns>Word value, or null if unmapped/unreadable</returns>
        public ushort? ReadViaPageTable(int pageTable, int logicalAddress)
        {
            int phys = TranslateViaPageTable(pageTable, logicalAddress);
            if (phys < 0)
                return null;
            return ReadPhysicalWordSafe((uint)phys);
        }

        /// <summary>
        /// Read multiple consecutive words from logical address space using a specific page table.
        /// Handles page boundary crossings correctly.
        /// </summary>
        /// <param name="pageTable">Page table number (e.g., 7 for DPIT)</param>
        /// <param name="logicalAddress">16-bit starting logical address</param>
        /// <param name="count">Number of words to read</param>
        /// <returns>Array of word values (null entries for unmapped/unreadable addresses)</returns>
        public ushort?[] ReadWordsViaPageTable(int pageTable, int logicalAddress, int count)
        {
            var result = new ushort?[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = ReadViaPageTable(pageTable, (logicalAddress + i) & 0xFFFF);
            }
            return result;
        }

        /// <summary>
        /// Read a word from a 24-bit physical address (LDXTX-style).
        /// This is how SINTRAN accesses segment tables, core maps, and register blocks
        /// that live outside any PIT's logical address space.
        /// Physical address = (bank &lt;&lt; 16) | offset
        /// </summary>
        /// <param name="bank">Bank number (T register value, 0-255)</param>
        /// <param name="offset">Offset within bank (0-65535)</param>
        /// <returns>Word value, or null if unreadable</returns>
        public ushort? ReadPhysicalBankWord(int bank, int offset)
        {
            uint physAddr = (uint)((bank & 0xFF) << 16) | (uint)(offset & 0xFFFF);
            return ReadPhysicalWordSafe(physAddr);
        }

        /// <summary>
        /// Read multiple consecutive words from physical bank address space (LDXTX-style).
        /// </summary>
        /// <param name="bank">Bank number</param>
        /// <param name="startOffset">Starting offset within bank</param>
        /// <param name="count">Number of words to read</param>
        /// <returns>Array of word values</returns>
        public ushort?[] ReadPhysicalBankWords(int bank, int startOffset, int count)
        {
            var result = new ushort?[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = ReadPhysicalBankWord(bank, startOffset + i);
            }
            return result;
        }

        /// <summary>
        /// SINTRAN DPIT page table number. DPIT is the Alternative Page Table
        /// used by all kernel levels for data access. DPIT = PIT #7 (octal).
        /// </summary>
        public const int DPIT = 7;

        // ═══════════════════════════════════════════════════════════════════
        // DEBUGGER TRANSLATION (PIL-scoped, side-effect free)
        //
        // These mirror Dbg_MapVirtualToPhysical() in the C reference emulator nd100x
        // (src/cpu/cpu_mms.c:979). They exist because the runtime translator
        // mapVirtualToPhysical() (CpuND100.MMS.cs:91) is unusable from a debugger: it
        // calls checkPageProtection(), can raise InternalInterruptLvl14, rewrites the
        // ring bits in regs.PCR[regs.PIL], and sets the Page-Used / Written-In-Page bits
        // in the page table. Inspecting memory must never do any of that.
        //
        // Two deliberate differences from the runtime path, both taken from nd100x:
        //
        //  1. The PIL is a PARAMETER, not read from CPU state. That is the whole point:
        //     it lets the debugger look at PIL 3's view of address 0 while the CPU is
        //     stopped at PIL 12. Each program level has its own PCR (regs.PCR[0..15]),
        //     and the PCR is what names the page table.
        //
        //  2. The I-space / D-space choice is FORCED by the caller and STS.PTM is ignored.
        //     ND-100 has no separate instruction/data page tables; what it has is the
        //     PCR's PT field (bits 9-10, "I-space") and its APT field (bits 7-8,
        //     "D-space"), and at runtime STS.PTM decides which is used. A debugger must
        //     be able to ask for either regardless of the current PTM -- nd100x's comment
        //     at cpu_mms.c:960-976 records that honouring STS.PTM here caused disassembly
        //     of overlay code to show D-space garbage instead of instructions.
        // ═══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Resolve which page table a given program level uses, without touching CPU state.
        /// </summary>
        /// <param name="pil">Program level 0-15. Values outside that range mean "current level".</param>
        /// <param name="useAPT">
        /// True to select the level's Alternative Page Table (the APT field of the PCR, i.e. D-space);
        /// false to select its normal Page Table (the PT field, i.e. I-space).
        /// </param>
        /// <param name="ptm">Receives the page-table mode (four or sixteen) implied by the PCR.</param>
        /// <returns>Page table number (0-3 in four-PT mode, 0-15 in sixteen-PT mode).</returns>
        private int Dbg_GetPageTableForPil(int pil, bool useAPT, out PageTableMode ptm)
        {
            int level = (pil >= 0 && pil <= 15) ? pil : regs.PIL;
            ushort pcr = regs.PCR[level];

            // Sixteen-page-table mode is an MMS2 option, enabled per level by PCR bit 2.
            bool sixteen = ((pcr & (1 << 2)) != 0) && (mmsType == MMSType.MMS2);
            ptm = sixteen ? PageTableMode.Sixteen : PageTableMode.Four;

            if (useAPT)
            {
                // D-space: Alternative Page Table field
                return sixteen ? ((pcr >> 7) & 0xF) : ((pcr >> 7) & 0x03);
            }

            // I-space: normal Page Table field
            return sixteen ? ((pcr >> 11) & 0xF) : ((pcr >> 9) & 0x03);
        }

        /// <summary>
        /// Translate a 16-bit virtual address to a physical word address using a specific program
        /// level's page table. Generates no traps and does not modify PGU/WIP bits, so it is safe to
        /// call from debugger command handlers while the CPU is stopped.
        /// </summary>
        /// <param name="virtualAddress">16-bit virtual address.</param>
        /// <param name="useAPT">True for D-space (APT), false for I-space (PT).</param>
        /// <param name="pil">Program level 0-15, or -1 for the current level.</param>
        /// <returns>Physical word address, or -1 if unmapped or out of range.</returns>
        public int Dbg_MapVirtualToPhysical(uint virtualAddress, bool useAPT, int pil)
        {
            virtualAddress &= 0xFFFF;

            int level = (pil >= 0 && pil <= 15) ? pil : regs.PIL;
            ushort pcr = regs.PCR[level];
            byte ring = (byte)(pcr & 0x03);

            // Ring 3 sees page-table RAM in the shadow of normal RAM; the physical accessor handles it.
            if ((ring == 3) && mmu.IsAddressShadowMemory(virtualAddress, pcr, false))
                return (int)virtualAddress;

            // Paging off: physical == virtual.
            if (regs.PONI == false)
                return (int)(virtualAddress & 0xFFFF);

            uint dip = virtualAddress & 0x3FF;         // displacement in page (low 10 bits)
            uint vpn = (virtualAddress >> 10) & 0x3F;  // virtual page number (high 6 bits)

            PageTableMode ptm;
            int pageTable = Dbg_GetPageTableForPil(level, useAPT, out ptm);

            uint pte = regs.pagingTables.GetPageTableEntry((uint)pageTable, vpn, regs.SEXI, ptm);

            // No permission bits set at all means the page is simply not present. Note we test the
            // permission bits rather than the whole entry: a mapped page with a zero physical page
            // number is legal, so FullEntry == 0 alone would be the wrong test here.
            if ((pte & (7u << 29)) == 0)
                return -1;

            // SEXI (extended) mode widens the physical page number from 9 to 14 bits.
            uint ppn = regs.SEXI ? (pte & 0x3FFF) : (pte & 0x01FF);

            int physicalAddress = (int)(((ppn << 10) | dip) & 0xFFFFFF);
            return physicalAddress;
        }

        /// <summary>
        /// Read one word through a specific program level's page table. Side-effect free.
        /// </summary>
        /// <param name="virtualAddress">16-bit virtual address.</param>
        /// <param name="useAPT">True for D-space (APT), false for I-space (PT).</param>
        /// <param name="pil">Program level 0-15, or -1 for the current level.</param>
        /// <returns>Word value, or null if the page is unmapped or the read failed.</returns>
        public ushort? Dbg_ReadVirtualWord(uint virtualAddress, bool useAPT, int pil)
        {
            int phys = Dbg_MapVirtualToPhysical(virtualAddress, useAPT, pil);
            if (phys < 0) return null;
            // The page tables themselves, where the CPU's own read finds them (ReadPhysicalMemory).
            if (Dbg_IsPageTableMemory((uint)phys, pil))
                return regs.pagingTables.Read((uint)phys, regs.SEXI);
            return ReadPhysicalWordSafe((uint)phys);
        }

        /// <summary>
        /// Write one word through a specific program level's page table. Bypasses page protection
        /// (a debugger is allowed to write a write-protected page) but still generates no traps.
        /// </summary>
        /// <param name="virtualAddress">16-bit virtual address.</param>
        /// <param name="value">Word to write.</param>
        /// <param name="useAPT">True for D-space (APT), false for I-space (PT).</param>
        /// <param name="pil">Program level 0-15, or -1 for the current level.</param>
        /// <returns>True if the word was written; false if the page is unmapped.</returns>
        public bool Dbg_WriteVirtualWord(uint virtualAddress, ushort value, bool useAPT, int pil)
        {
            int phys = Dbg_MapVirtualToPhysical(virtualAddress, useAPT, pil);
            if (phys < 0) return false;
            // The page tables themselves, where the CPU's own write puts the word (WritePhysicalMemory).
            if (Dbg_IsPageTableMemory((uint)phys, pil))
            {
                regs.pagingTables.Write((uint)phys, value, regs.SEXI);
                return true;
            }
            return Dbg_WritePhysicalWord((uint)phys, value);
        }

        /// <summary>
        /// True when a program on this level that reads the address gets a word of the page tables and
        /// not of main memory: with paging off, or in ring 3, at the top of the 16-bit address space.
        /// </summary>
        private bool Dbg_IsPageTableMemory(uint physicalAddress, int pil)
        {
            int level = (pil >= 0 && pil <= 15) ? pil : regs.PIL;
            return mmu.IsAddressShadowMemory(physicalAddress, regs.PCR[level], false);
        }

        /// <summary>
        /// Disassemble a single instruction from a raw opcode word that the caller has already read
        /// (through whichever page table it wanted).
        ///
        /// The normal disassembly path goes through FetchInstruction(), which reads the word with
        /// FetchVirtualMemory() -- i.e. through the CURRENT level's standard page table, with full
        /// trap side effects. That is wrong for a debugger asking about a different PIL, and unsafe
        /// while merely inspecting code. Decoding a word the caller supplies avoids both problems.
        /// </summary>
        /// <param name="address">Word address the opcode was read from (used for relative operands).</param>
        /// <param name="opcode">The 16-bit opcode word.</param>
        /// <returns>The disassembled instruction text.</returns>
        public string DisassembleWord(uint address, ushort opcode)
        {
            // safeToCalcIndirectEA: false -- resolving an indirect effective address would mean another
            // memory read through the current level, which is exactly what we are avoiding here.
            FetchedInstruction fi = CreateInstruction(address, opcode, false);

            DisAssembler da = disassembler as DisAssembler;
            if (da == null) return string.Empty;

            return da.DissasmLine(fi, address);
        }

        /// <summary>
        /// Write one word to a 24-bit physical word address, bypassing the MMU. Side-effect free
        /// with respect to CPU state (no traps, no watchpoint hooks).
        /// </summary>
        /// <param name="physicalAddress">24-bit physical word address.</param>
        /// <param name="value">Word to write.</param>
        /// <returns>True on success.</returns>
        public bool Dbg_WritePhysicalWord(uint physicalAddress, ushort value)
        {
            if (Bus == null) return false;
            if (physicalAddress > 0xFFFFFF) return false;

            try
            {
                // Physical addresses are WORD addresses; the byte-addressed bus needs them doubled.
                Bus.WriteMemory16(physicalAddress << 1, value);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
