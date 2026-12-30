//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.CPU.ND500.Helpers;
using RetroCore.CPU.ND500.Helpers.Headers;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    // Puts a program or data in a segment and makes the tables for it.
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // SEGMENT-SPECIFIC LOADING API
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load program binary into specific segment of a domain
        /// Low-level API for fine-grained control over segment loading
        /// Reference: ND500_MMU_DOMAIN_MASTER_REFERENCE.md - Segment-Aware Program Loader
        /// </summary>
        /// <param name="programData">Binary program data to load</param>
        /// <param name="segment">Target segment number (0-31)</param>
        /// <param name="domain">Target domain number (0-255)</param>
        /// <param name="writable">True if segment should be writable</param>
        /// <param name="indexMode">PST indexing mode (PS_AZI, PS_ASI, PS_ADI)</param>
        /// <param name="userAccessible">Asks for a segment a user program may use. This method does not use it.</param>
        /// <returns>Physical page frame number where program was loaded</returns>
        public uint LoadProgramToSegment(byte[] programData, uint segment, uint domain,
                                         bool writable = false, byte indexMode = PS_AZI, bool userAccessible = false)
        {

            //TODO: analyse what userAccessible is and how to use it properly in SetupDomainCapability

            if (segment > 31)
                throw new ArgumentException($"Invalid segment number: {segment}. Must be 0-31.");

            if (domain >= MAXDOM)
                throw new ArgumentException($"Invalid domain number: {domain}. Must be 0-255.");

            if (PST == null)
                throw new InvalidOperationException("MMU not initialized. Initialize MMU before loading segments.");

            // Calculate pages needed (round up to 2KB page size)
            int pagesNeeded = (programData.Length + NBPG - 1) / NBPG;

            // Allocate physical pages
            uint basePFN = AllocatePhysicalPages(pagesNeeded);
            uint physicalAddr = PFNToPhysical(basePFN);

            // Write program data to physical memory
            for (int i = 0; i < programData.Length; i++)
            {
                Bus.WriteMemory(physicalAddr + (uint)i, programData[i]);
            }

            // Allocate PST index for this segment
            // Use domain-specific range to avoid conflicts
            int psn = 3000 + ((int)domain * 32) + (int)segment;

            // Setup PST entry
            PST[psn].IndexMode = indexMode;
            PST[psn].PhysicalPFN = basePFN;

            // Setup domain capability for this segment
            SetupDomainCapability(domain, segment, (uint)psn, writable, isProgram: false);

            Logger.Log($"ND-500: Loaded {programData.Length} bytes to Domain {domain}, Segment {segment}, PSN {psn}, PFN {basePFN}", Logger.LogLevel.Machine);

            return basePFN;
        }

        /// <summary>
        /// Load program from file into specific segment
        /// Convenience wrapper around LoadProgramToSegment()
        /// </summary>
        /// <param name="filename">Path to binary file to load</param>
        /// <param name="segment">Target segment number (0-31)</param>
        /// <param name="domain">Target domain number (0-255)</param>
        /// <param name="writable">True if segment should be writable</param>
        /// <returns>Physical page frame number where program was loaded</returns>
        public uint LoadFileToSegment(string filename, uint segment, uint domain, bool writable = false)
        {
            if (!File.Exists(filename))
                throw new FileNotFoundException($"File not found: {filename}");

            byte[] data = File.ReadAllBytes(filename);
            return LoadProgramToSegment(data, segment, domain, writable);
        }

        /// <summary>
        /// Setup a Physical Segment Table (PST) entry
        /// Maps a physical segment number to a physical page frame
        /// Used by MMUSETUP debugger command and bootloader code
        /// </summary>
        /// <param name="psn">Physical Segment Number (0-8191)</param>
        /// <param name="indexMode">Indexing mode (PS_AZI=0, PS_ASI=1, PS_ADI=2)</param>
        /// <param name="pfn">Physical Page Frame Number</param>
        public void SetupPSTEntry(uint psn, byte indexMode, uint pfn)
        {
            if (psn >= MAX_PST)
                throw new ArgumentException($"Invalid PSN: {psn}. Must be 0-8191.");

            if (indexMode > 2)
                throw new ArgumentException($"Invalid index mode: {indexMode}. Must be 0 (PS_AZI), 1 (PS_ASI), or 2 (PS_ADI).");

            PST[psn].IndexMode = indexMode;
            PST[psn].PhysicalPFN = pfn & 0x3FFFFFFF;  // 30 bits
        }

        /// <summary>
        /// Setup domain capability for accessing a segment
        /// Configures PCB entry to grant domain access to a specific segment
        /// Reference: ND500_MMU_DOMAIN_MASTER_REFERENCE.md - Domain Capability Setup
        /// </summary>
        /// <param name="domain">Domain number (0-255)</param>
        /// <param name="segment">Segment number (0-31)</param>
        /// <param name="psn">Physical Segment Number from PST</param>
        /// <param name="writable">True to grant write permission</param>
        /// <param name="isProgram">True to setup as program capability (PC[]), false for data capability (DC[])</param>
        /// <param name="userAccessible">True to make segment accessible in user mode (PAC flag)</param>
        /// <param name="shared">True to mark segment as shared/non-cacheable (SHS flag)</param>
        public void SetupDomainCapability(uint domain, uint segment, uint psn,
                                          bool writable, bool isProgram = false,
                                          bool userAccessible = false, bool shared = false)
        {
            if (domain >= MAXDOM)
                throw new ArgumentException($"Invalid domain number: {domain}. Must be 0-255.");

            if (segment > 31)
                throw new ArgumentException($"Invalid segment number: {segment}. Must be 0-31.");

            if (psn >= MAX_PST)
                throw new ArgumentException($"Invalid PSN: {psn}. Must be 0-8191.");

            ProcessControlBlock pcb = PCBTable[domain];

            // Build capability value
            ushort capability = (ushort)(psn & 0x1FFF);  // PSN in bits 0-12

            if (isProgram)
            {
                // Program capability (PC[segment])
                // Bit 15 = 0 for direct segment
                pcb.ProgramCapabilities[segment] = capability;
                Logger.Log($"ND-500: Set PC[{segment}] for domain {domain} → PSN {psn}", Logger.LogLevel.Machine);
            }
            else
            {
                // Data capability (DC[segment])
                if (writable)
                    capability |= DC_WRP;  // Bit 15: Write permission

                if (userAccessible)
                    capability |= DC_PAC;  // Bit 14: User mode access

                if (shared)
                    capability |= DC_SHS;  // Bit 13: Shared segment (no cache)

                pcb.DataCapabilities[segment] = capability;

                string flags = "";
                if (writable) flags += "W";
                else flags += "R";
                if (userAccessible) flags += "U";
                if (shared) flags += "S";

                Logger.Log($"ND-500: Set DC[{segment}] for domain {domain} → PSN {psn} [{flags}]", Logger.LogLevel.Machine);
            }
        }

        /// <summary>
        /// Load a raw byte image directly into physical memory. Physical addresses below the MPM
        /// window size route to the MPM window (via WritePhysical8 -> WriteMpmByte) exactly like the
        /// CPU's own fetch/data path, so the bytes read back byte-for-byte during execution.
        /// Used to inject the REAL swapper macro-code (SWAPPER-K01.PSEG/.DSEG) over the 5800's
        /// data-only placeholder image so the functional CpuND500 can execute the genuine swapper
        /// (D4, 2026-07-19 - Ronny's "load + run the real swapper" path).
        /// </summary>
        public void LoadPhysicalImage(uint physByteBase, byte[] data)
        {
            if (data == null) return;
            for (int i = 0; i < data.Length; i++)
                WritePhysical8(physByteBase + (uint)i, data[i], RetroCore.Abstractions.Memory.MemoryAccessType.Write);
        }

        /// <summary>
        /// Map an ALREADY-POPULATED physical byte region into a domain's segment WITHOUT
        /// allocating or copying - i.e. point the MMU at pages that some other agent has
        /// already filled (here: a swapper/domain image the ND-100 DMA'd into the MPM window
        /// via 14B RESIWR). Builds a single-level (PS_ASI) page table whose PTEs reference the
        /// existing physical page frames, then installs the PST entry + domain capability so
        /// the segment's logical addresses (base 0) translate to physByteBase + offset.
        ///
        /// D4 SWAPPER FIX (2026-07-19): SINTRAN starts the ND500 swapper via a 23B 3START whose
        /// 21B register image sets P = logical 0x04 but carries NO segment/MMU descriptor - on real
        /// hardware the placement/microcode builds the PSEG/DSEG page tables. The functional
        /// CpuND500 never got them, so logical P resolved to unmapped memory (executed 0x55 garbage
        /// and trapped). This installs the equivalent mapping so the CPU fetches the real image.
        ///
        /// Routing note: the referenced image frames route to the MPM window automatically
        /// (RouteToMpm sends any physical &lt; mpmSize to the window). The PAGE TABLE is written
        /// through the SAME routed path the MMU walk reads it back on - see the CORRECTION below.
        ///
        /// Single-level only: byteLen must map to &lt;= 512 pages (1 MB). Logical base is 0.
        /// Write permission (DSEG built at runtime) is granted via the DATA capability (DC_WRP);
        /// program capabilities are fetch-only. Returns the PSN used.
        /// </summary>
        public uint MapExistingPhysicalRegion(uint domain, uint segment, bool isProgram,
                                              uint physByteBase, uint byteLen, bool writable)
        {
            uint pageCount = ((byteLen + (uint)NBPG - 1) / (uint)NBPG);
            if (pageCount == 0) pageCount = 1;
            if (pageCount > 512)
                throw new ArgumentException(
                    $"MapExistingPhysicalRegion: {pageCount} pages exceeds the single-level (PS_ASI) max of 512.");

            uint basePFN = physByteBase >> PGSHIFT;

            // The page table is allocated from physical page space and must be written through
            // the SAME routing the MMU walk uses to read it (see the PTE write below).
            uint pageTablePFN = AllocatePhysicalPages(1);
            uint pageTableAddr = PFNToPhysical(pageTablePFN);
            for (uint p = 0; p < pageCount; p++)
            {
                // PTE layout, per ReadPageTableEntry/WritePageTableEntry (CpuND500.MMU.cs):
                //   bits 29-0 = physical page number, bit 31 = PROTECTION (0 writable, 1 read-only).
                // There is NO valid bit - validity is "PFN != 0" (PageTableEntry.IsValid). An
                // earlier version set bit 0 unconditionally, mistaking it for a present bit, which
                // marked EVERY mapped page read-only: the swapper then trapped "PROTECT VIOLATION"
                // on its first data WRITE (VA 0x08024255) even though its capability was correct.
                // Point straight at the EXISTING image frames.
                uint pte = (basePFN + p) | (writable ? 0u : PTE_READONLY);

                // CORRECTION 2026-07-30: this used SystemBus.WriteMemory32, but the MMU walk
                // reads PTEs with ReadPageTableEntry -> ReadPhysical32, which ROUTES any
                // physical address below mpmSize into the MPM window (RouteToMpm). So whenever
                // AllocatePhysicalPages handed back a page below the MPM size, the table was
                // written to LOCAL memory and read back from the MPM - every PTE came back 0,
                // i.e. "page not present", and the process page-faulted on its first data
                // access. It only ever worked because the live SINTRAN harness happened to
                // allocate page tables ABOVE the window, where both paths agree.
                // ReadPageTableEntry's own comment already warns that the reader and the PST
                // reader "must agree or a walk half-resolves" - the WRITER has to agree too.
                WritePhysical32(pageTableAddr + p * 4, pte);
            }

            // ── ZERO THE REST OF THE PAGE-TABLE PAGE, THROUGH THE SAME ROUTING.
            // (2026-08-23, MEASURED.) The correction above fixed the PTE WRITES
            // to use WritePhysical32, but AllocatePhysicalPages still zeroes its
            // pages with SystemBus.WriteMemory32 - the very path that comment
            // warns about. So for any page-table page BELOW mpmSize the zeroing
            // lands in LOCAL memory while the MMU walk reads it back from the
            // MPM window, and the entries this loop did not write come back as
            // whatever the MPM happened to hold.
            //
            // That is not a harmless leftover: there is NO valid bit in a PTE -
            // validity is PFN != 0 (PageTableEntry.IsValid) - so a garbage entry
            // reads as VALID, resolves to a garbage physical page, and returns
            // fill WITHOUT RAISING A FAULT. An access past the end of a mapped
            // region then corrupts silently instead of trapping.
            //
            // HONEST SCOPE - this did NOT fix the swapper. It was made to test
            // the theory that the real-CPU lane's swapper failure came from
            // reading past its mapped DSEG (mapped 0x00024800+0x35800 = 107 of
            // the 512 entries this table holds; the swapper's Table A slot
            // table sits at 0x08038000 = segment-1 offset 0x38000, 0x2800 past
            // the mapped end) through a garbage PTE. MEASURED BEFORE AND AFTER
            // this change: identical - TRAPS POSTED = 0 at every step,
            // R = 0x55555555, same stop P = 0x08000687, same "Fatal error from
            // Swapper". So that theory is REFUTED: whatever produces the
            // 0x55555555 is not an out-of-range walk through this table.
            //
            // Kept anyway because it is correct independently of that theory:
            // unused entries in a page table MUST read as not-present, and
            // reading them back through a different routing than they were
            // written is the exact defect the 2026-07-30 correction above
            // documents. Left in so the next person does not have to
            // re-discover the routing mismatch.
            //
            // Zeroed here rather than in AllocatePhysicalPages so the change
            // stays contained to the MMU mapping path; the allocator has other
            // callers whose routing has not been audited.
            uint entriesPerTable = (uint)NBPG / 4u;
            for (uint p = pageCount; p < entriesPerTable; p++)
            {
                WritePhysical32(pageTableAddr + p * 4, 0);
            }

            uint psn = (uint)AllocatePSTEntry();
            SetupPSTEntry(psn, PS_ASI, pageTablePFN);
            // userAccessible: true (DC_PAC) - REQUIRED, and an emulator-side ASSUMPTION.
            // TranslateVirtualAddress STEP 5 faults every data access when the PCB is not privileged
            // AND DC_PAC is clear ("user access to kernel segment"). SINTRAN never hands us its real
            // capability word over the mailbox - it only DMAs the page tables - so we cannot copy the
            // genuine PAC/privilege bits. Granting access is what makes the mapping usable; it is
            // deliberately PERMISSIVE (it cannot cause a false protect violation, only miss a real
            // one). Verified live 2026-07-19: without it the swapper trapped "PROTECT VIOLATION /
            // DATA segment READ access" at its very first data read (logical segment 0 offset 0).
            SetupDomainCapability(domain, segment, psn, writable, isProgram, userAccessible: true);
            Logger.Log(
                $"ND-500: MapExistingPhysicalRegion dom{domain} seg{segment} {(isProgram ? "PROG" : "DATA")} " +
                $"logical 0..0x{pageCount * (uint)NBPG:X} -> phys 0x{physByteBase:X} ({pageCount} pages) via PST[{psn}]",
                Logger.LogLevel.Machine);
            return psn;
        }

        /// <summary>
        /// Allocate and initialize a scratch segment for MON 422 (GSWSP).
        ///
        /// This method mirrors the C implementation in nd500_segment_alloc.c:
        /// 1. Finds a free segment if requestedSegment is 0
        /// 2. Allocates physical memory (rounded up to page boundary)
        /// 3. Zero-initializes the allocated memory
        /// 4. Sets up PST entry with appropriate indexing mode
        /// 5. Configures data capability with write permission
        ///
        /// Reference: nd500_mon_allocate_segment in nd500_segment_alloc.c
        /// </summary>
        /// <param name="domain">Domain number (0-255)</param>
        /// <param name="sizeInBytes">Size of segment in bytes</param>
        /// <param name="requestedSegment">Requested segment number (0 = auto-assign)</param>
        /// <param name="assignedSegment">Output: Actually assigned segment number</param>
        /// <returns>True if allocation succeeded, false otherwise</returns>
        public bool AllocateScratchSegment(uint domain, uint sizeInBytes, uint requestedSegment, out uint assignedSegment)
        {
            assignedSegment = 0;

            if (domain >= MAXDOM)
            {
                Logger.Log($"ND-500: AllocateScratchSegment: Invalid domain {domain}", Logger.LogLevel.Machine);
                return false;
            }

            if (PST == null)
            {
                Logger.Log($"ND-500: AllocateScratchSegment: MMU not initialized", Logger.LogLevel.Machine);
                return false;
            }

            // Step 1: Determine segment number
            uint segment;
            if (requestedSegment == 0)
            {
                // Auto-assign: find a free segment in this domain
                // Segments 0-30 are available, segment 31 is reserved for SINTRAN
                segment = FindFreeSegmentInDomain(domain);
                if (segment == 0)
                {
                    Logger.Log($"ND-500: AllocateScratchSegment: No free segments in domain {domain}", Logger.LogLevel.Machine);
                    return false;
                }
            }
            else if (requestedSegment <= 30)
            {
                segment = requestedSegment;
                // Check if segment is already in use
                ProcessControlBlock pcb = PCBTable[domain];
                if (pcb.DataCapabilities[segment] != 0)
                {
                    Logger.Log($"ND-500: AllocateScratchSegment: Segment {segment} already in use in domain {domain}", Logger.LogLevel.Machine);
                    return false;
                }
            }
            else
            {
                Logger.Log($"ND-500: AllocateScratchSegment: Invalid segment {requestedSegment} (must be 0-30)", Logger.LogLevel.Machine);
                return false;
            }

            // Step 2: Calculate pages needed (round up to 2KB page boundary)
            uint pagesNeeded = (sizeInBytes + (uint)NBPG - 1) / (uint)NBPG;
            if (pagesNeeded == 0)
                pagesNeeded = 1;  // Minimum 1 page

            // Step 3: Allocate physical pages
            uint basePFN;
            try
            {
                basePFN = AllocatePhysicalPages((int)pagesNeeded);
            }
            catch (OutOfMemoryException ex)
            {
                Logger.Log($"ND-500: AllocateScratchSegment: {ex.Message}", Logger.LogLevel.Machine);
                return false;
            }

            // Step 4: Zero-initialize allocated memory
            uint physicalAddr = PFNToPhysical(basePFN);
            uint totalBytes = pagesNeeded * (uint)NBPG;
            for (uint i = 0; i < totalBytes; i++)
            {
                Bus.WriteMemory(physicalAddr + i, 0);
            }

            // Step 5: Allocate and setup PST entry
            int psn;
            try
            {
                psn = AllocatePSTEntry();
            }
            catch (OutOfMemoryException ex)
            {
                // Rollback: free the physical pages we allocated
                FreePhysicalPages(basePFN, (int)pagesNeeded);
                Logger.Log($"ND-500: AllocateScratchSegment: {ex.Message}", Logger.LogLevel.Machine);
                return false;
            }

            // Setup PST entry
            // For small segments (1 page): use PS_AZI (direct addressing)
            // For larger segments: use PS_ASI (single-level page table)
            if (pagesNeeded == 1)
            {
                // Direct addressing: PST entry points directly to the physical page
                PST[psn].IndexMode = (byte)PS_AZI;
                PST[psn].PhysicalPFN = basePFN;
                Logger.Log($"ND-500: AllocateScratchSegment: PST[{psn}] -> PFN {basePFN} (PS_AZI)", Logger.LogLevel.Machine);
            }
            else
            {
                // Single-level paging: allocate page table and setup PTEs
                uint pageTablePFN;
                try
                {
                    pageTablePFN = AllocatePhysicalPages(1);  // 1 page for page table (512 entries)
                }
                catch (OutOfMemoryException)
                {
                    // Rollback
                    FreePhysicalPages(basePFN, (int)pagesNeeded);
                    FreePSTEntry(psn);
                    Logger.Log($"ND-500: AllocateScratchSegment: Failed to allocate page table", Logger.LogLevel.Machine);
                    return false;
                }

                // Setup page table entries
                // PTE format: [31]=protection (0=RW, 1=RO), [30]=must be 0, [29:0]=page number
                // MMU extracts the page number as: pte & 0x3FFFFFFF
                uint pageTableAddr = PFNToPhysical(pageTablePFN);
                for (uint i = 0; i < pagesNeeded && i < 512; i++)
                {
                    uint pfn = basePFN + i;
                    uint pte = pfn;  // page number in bits 29-0, bit 31 clear = writable
                    uint pteAddr = pageTableAddr + (i * 4);
                    // Write PTE in big-endian format
                    Bus.WriteMemory(pteAddr, (byte)(pte >> 24));
                    Bus.WriteMemory(pteAddr + 1, (byte)(pte >> 16));
                    Bus.WriteMemory(pteAddr + 2, (byte)(pte >> 8));
                    Bus.WriteMemory(pteAddr + 3, (byte)(pte & 0xFF));
                }

                // PST entry points to page table
                PST[psn].IndexMode = (byte)PS_ASI;
                PST[psn].PhysicalPFN = pageTablePFN;
                Logger.Log($"ND-500: AllocateScratchSegment: PST[{psn}] -> Page Table at PFN {pageTablePFN} (PS_ASI, {pagesNeeded} pages)", Logger.LogLevel.Machine);
            }

            // Step 6: Setup data capability with write permission
            SetupDomainCapability(domain, segment, (uint)psn,
                writable: true,
                isProgram: false,
                userAccessible: true,  // Accessible in user mode
                shared: false);

            assignedSegment = segment;

            Logger.Log($"ND-500: AllocateScratchSegment: Domain {domain}, Segment {segment}, Size {sizeInBytes} bytes ({pagesNeeded} pages), PSN {psn}, PFN {basePFN}", Logger.LogLevel.Machine);

            return true;
        }

        /// <summary>
        /// Find a free segment in a domain (for auto-assignment).
        /// Segments 1-30 are available (0 and 31 are typically reserved).
        /// </summary>
        /// <param name="domain">Domain number</param>
        /// <returns>Free segment number, or 0 if none available</returns>
        private uint FindFreeSegmentInDomain(uint domain)
        {
            if (domain >= MAXDOM)
                return 0;

            ProcessControlBlock pcb = PCBTable[domain];

            // Start from segment 2 (after segments 0 and 1 used by DOM loader)
            // This matches the C nd500x behavior in nd500_segment_alloc.c
            for (uint seg = 2; seg <= 30; seg++)
            {
                if (pcb.DataCapabilities[seg] == 0 && pcb.ProgramCapabilities[seg] == 0)
                    return seg;
            }

            return 0;  // No free segment found
        }

        /// <summary>
        /// Create indirect segment capability for cross-domain calls
        /// Sets up PC[segment] to point to another domain's segment
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 324-415
        /// </summary>
        /// <param name="sourceDomain">Domain making the call</param>
        /// <param name="sourceSegment">Segment number in source domain</param>
        /// <param name="targetDomain">Domain being called</param>
        /// <param name="targetSegment">Segment number in target domain</param>
        /// <param name="isOtherMachine">True to set PC_OMC flag for ND-100 communication</param>
        public void CreateIndirectSegment(uint sourceDomain, uint sourceSegment,
                                          uint targetDomain, uint targetSegment,
                                          bool isOtherMachine = false)
        {
            if (sourceDomain >= MAXDOM || targetDomain >= MAXDOM)
                throw new ArgumentException("Invalid domain number. Must be 0-255.");

            if (sourceSegment > 31 || targetSegment > 31)
                throw new ArgumentException("Invalid segment number. Must be 0-31.");

            // Build indirect capability:
            // Bit 15 = 1 (indirect)
            // Bit 14 = PC_OMC flag (other machine)
            // Bits 13-5 = target domain (9 bits)
            // Bits 4-0 = target segment (5 bits)
            ushort capability = 0x8000;  // Indirect flag

            if (isOtherMachine)
                capability |= 0x4000;  // PC_OMC flag

            capability |= (ushort)((targetDomain & 0x1FF) << 5);  // Domain in bits 13-5
            capability |= (ushort)(targetSegment & 0x1F);          // Segment in bits 4-0

            ProcessControlBlock sourcePCB = PCBTable[sourceDomain];
            sourcePCB.ProgramCapabilities[sourceSegment] = capability;

            Logger.Log($"ND-500: Created indirect segment: Domain {sourceDomain} Seg {sourceSegment} → Domain {targetDomain} Seg {targetSegment} (PC_OMC={isOtherMachine})", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Copy byte array to physical memory via SystemBus
        /// </summary>
        /// <param name="physAddr">Physical address to write to</param>
        /// <param name="data">Data to copy</param>
        private void CopyToPhysicalMemory(uint physAddr, byte[] data)
        {
            if (data == null || data.Length == 0)
                return;

            for (int i = 0; i < data.Length; i++)
            {
                Bus.WriteMemory(physAddr + (uint)i, data[i]);
            }
        }

        /// <summary>
        /// Setup Start Address Vector for indirect segment
        /// Writes vector table at offset 0 of target segment
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 381-403
        /// </summary>
        /// <param name="domain">Target domain containing the segment</param>
        /// <param name="segment">Target segment number</param>
        /// <param name="vectorTable">Array of entry point addresses (32-bit each)</param>
        public void SetupStartAddressVector(uint domain, uint segment, uint[] vectorTable)
        {
            if (domain >= MAXDOM)
                throw new ArgumentException("Invalid domain number. Must be 0-255.");

            if (segment > 31)
                throw new ArgumentException("Invalid segment number. Must be 0-31.");

            if (vectorTable == null || vectorTable.Length == 0)
                throw new ArgumentException("Vector table cannot be null or empty");

            // Construct virtual address for segment offset 0
            uint virtualAddress = (segment << 27);  // Segment in bits 31-27

            // Temporarily switch to target domain for writing
            uint savedCAD = regs.CAD;
            uint savedCED = regs.CED;

            try
            {
                regs.CAD = domain;
                regs.CED = domain;

                // Write vector table entries (4 bytes each)
                for (int i = 0; i < vectorTable.Length; i++)
                {
                    uint vectorAddr = virtualAddress + (uint)(i * 4);
                    uint entryPoint = vectorTable[i];

                    // Write 32-bit address (big-endian: MSB at lowest address)
                    WriteVirtualMemory(vectorAddr, (byte)((entryPoint >> 24) & 0xFF));
                    WriteVirtualMemory(vectorAddr + 1, (byte)((entryPoint >> 16) & 0xFF));
                    WriteVirtualMemory(vectorAddr + 2, (byte)((entryPoint >> 8) & 0xFF));
                    WriteVirtualMemory(vectorAddr + 3, (byte)(entryPoint & 0xFF));
                }

                Logger.Log($"ND-500: Setup Start Address Vector in Domain {domain} Seg {segment}: {vectorTable.Length} entries", Logger.LogLevel.Machine);
            }
            finally
            {
                // Restore domain context
                regs.CAD = savedCAD;
                regs.CED = savedCED;
            }
        }
    }
}
