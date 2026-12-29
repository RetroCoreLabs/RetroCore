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
    // Loads a :DOM file into a domain, and takes a domain out again.
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // DOM FILE LOADING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load ND-500 DOM (Domain) file into specified domain
        ///
        /// Complete DOM loading process:
        /// 1. Parse DOM file (header + all segments)
        /// 2. Allocate physical pages for each segment
        /// 3. Copy segment data to physical RAM
        /// 4. Create PST entries mapping virtual segments to physical pages
        /// 5. Create PCB capabilities for this domain
        /// 6. Setup indirect segments (virtual segments) if any
        /// 7. Initialize trap handlers and domain state
        /// 8. Optionally set entry point and enable MMU
        ///
        /// Reference: E:\Dev\Ronny\NDInsight\Developer\Workflow\LINKING-GUIDE-500-DEEP-DIVE.md
        /// Reference: E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\Helpers\DOMStructure.cs
        /// </summary>
        /// <param name="domFilePath">Path to DOM file (e.g., "program.dom")</param>
        /// <param name="targetDomain">Target domain number (0-255, 0=kernel)</param>
        /// <param name="autoStart">If true, set PC and enable MMU for immediate execution</param>
        /// <param name="verbose">If true, include detailed DOM header information in the log</param>
        /// <returns>Load log containing loading details (verbose mode includes full DOM header dump)</returns>
        /// <exception cref="FileNotFoundException">If DOM file not found</exception>
        /// <exception cref="ArgumentException">If invalid domain number</exception>
        /// <exception cref="OutOfMemoryException">If insufficient physical memory or PST entries</exception>
        public string LoadDOMFile(string domFilePath, byte targetDomain, bool autoStart = false, bool verbose = false)
        {
            // Validate domain number
            if (targetDomain >= MAXDOM)
                throw new ArgumentException($"Invalid domain: {targetDomain}. Must be 0-255.");


            // Create log to store detailed loading information
            var log = new StringBuilder();

            log.AppendLine("═══════════════════════════════════════════════");
            log.AppendLine($"ND-500: Loading DOM file: {Path.GetFileName(domFilePath)}");
            log.AppendLine($"  Target Domain: {targetDomain}");
            log.AppendLine("═══════════════════════════════════════════════");

            // ═════════════════════════════════════════════════════
            // STEP 1: PARSE DOM FILE
            // ═════════════════════════════════════════════════════

            var domFile = DOMLoaders.LoadDomFile(domFilePath);

            // A file is only a DOMAIN file when its header says so (FileHeader flag bit 4). A
            // SEGMENT file, or a file whose header is blank, leaves DOMhdr null - and every line
            // below reads it. Without this check the caller got a bare NullReferenceException from
            // deep inside the loader with nothing naming the file or the reason.
            //
            // Found by pointing the real-program test at HELLO2.DOM in the GUEST area, whose first
            // 4096 bytes are all zeros: it carries the .DOM name but is not a domain file.
            if (domFile.DOMhdr == null)
            {
                throw new ArgumentException(
                    $"'{Path.GetFileName(domFilePath)}' is not an ND-500 DOMAIN file " +
                    $"(file type {domFile.FileType}, header flags {domFile.FileHeader.Flags}). " +
                    "A domain file has flag bit 4 set; a segment file or an empty/zeroed header does not.");
            }

            log.AppendLine(domFile.DumpInfo(verbose: verbose));

            // Always enable MMU when loading a domain (MMU infrastructure already initialized in constructor)
            EnableMMU();
            // DEBUG: Debug.WriteLine("  MMU enabled for domain loading");

            // Mark domain as in use
            if (!domainsInUse[targetDomain])
                domainsInUse[targetDomain] = true;

            // ═════════════════════════════════════════════════════
            // STEP 2: GET PCB FOR THIS DOMAIN
            // ═════════════════════════════════════════════════════

            ProcessControlBlock pcb = PCBTable[targetDomain];

            // A REUSED domain must start with a CLEAN capability table. FreeDomain only flips the
            // in-use flag; the PCB keeps the previous occupant's Program/Data capabilities. The
            // shell runs every program through AllocateDomain -> LoadDOMFile -> FreeDomain, so NC's
            // compile left its MON 422B scratch segments in DC[2..4] of domain 1 - and when the
            // ND LINKER reused domain 1, GSWSP's first-free scan skipped to segment 5 while the C
            // emulator (fresh per-program segment state) assigned 2. The linker embeds that scratch
            // segment number in the pointers it builds, so every scratch-space descriptor diverged
            // and the OPEN-DOMAIN path crashed in Sloca on a mis-tagged pointer. Found 2026-08-09
            // via the pinned-clock register-stream diff (first data divergence: GSWSP out-param 5
            // vs 2 at 0xB0027D6C). The C's per-program growable-segment state save/restore is the
            // behaviour being matched; clearing the capability table here gives the same "fresh
            // domain" the C sees.
            for (int cap = 0; cap < 32; cap++)
            {
                pcb.ProgramCapabilities[cap] = 0;
                pcb.DataCapabilities[cap] = 0;
            }

            // ═════════════════════════════════════════════════════
            // STEP 3: SETUP DOMAIN-LEVEL PROPERTIES
            // ═════════════════════════════════════════════════════

            pcb.TrapHandlerAddress = domFile.DOMhdr.common.THA;
            pcb.OwnTrapEnable = (ulong)domFile.DOMhdr.common.OTE1;
            pcb.MotherTrapEnable = (ulong)domFile.DOMhdr.common.MTE;
            pcb.ChildTrapEnable = (ulong)domFile.DOMhdr.common.CTE;
            pcb.TrapEnableModMask = (ulong)domFile.DOMhdr.common.TEMM;

            // Initialize trap registers from DOM header (like C emulator does)
            // These registers control which traps are enabled at CPU level
            regs.THA = domFile.DOMhdr.common.THA;
            regs.OTE1 = domFile.DOMhdr.common.OTE1;
            regs.OTE2 = domFile.DOMhdr.common.OTE2;
            regs.MTE1 = domFile.DOMhdr.common.MTE1;
            regs.MTE2 = domFile.DOMhdr.common.MTE2;
            regs.CTE1 = domFile.DOMhdr.common.CTE1;
            regs.CTE2 = domFile.DOMhdr.common.CTE2;
            regs.TEMM1 = domFile.DOMhdr.common.TEMM1;
            regs.TEMM2 = domFile.DOMhdr.common.TEMM2;
            pcb.TopOfStack = domFile.DOMhdr.common.STADDR & 0xF8000000;  // Segment base ?? WHERE IS THIS DOCUMENTED
            pcb.LowerLimit = 0;
            pcb.HigherLimit = 0xFFFFFFFF;

            // Privileged mode only for Domain 0 (kernel)
            pcb.PrivilegedInstructionsAllowed = (targetDomain == 0);

            // DEBUG: Debug.WriteLine($"  THA: 0x{pcb.TrapHandlerAddress:X8}");
            // DEBUG: Debug.WriteLine($"  Privileged: {pcb.PrivilegedInstructionsAllowed}");

            // ═════════════════════════════════════════════════════
            // STEP 4: CREATE DOMAIN METADATA TRACKER
            // ═════════════════════════════════════════════════════

            var domainInfo = new LoadedDomainInfo
            {
                DomainNumber = targetDomain,
                DomainName = domFile.FileHeader.DomainName ?? "",
                EntryPoint = domFile.DOMhdr.common.STADDR,
                TrapHandler = domFile.DOMhdr.common.THA,
                IsLoaded = true
            };

            // ═════════════════════════════════════════════════════
            // STEP 4B: DETECT AND REPORT LINKED SEGMENTS
            // ═════════════════════════════════════════════════════

            string domFileDir = Path.GetDirectoryName(domFilePath) ?? "";

            for (int segNum = 0; segNum < DOMHeader.MAX_SEGMENTS; segNum++)
            {
                var segDesc = domFile.DOMhdr.SegmentDescriptors[segNum];
                if (!segDesc.IsLinkedSegment)
                    continue;

                // This segment references external SEG file(s)
                var linkedInfo = new LoadedDomainInfo.LinkedSegmentInfo
                {
                    SegmentNumber = segNum,
                    ProgramFileName = segDesc.ProgramName ?? "",
                    ProgramLinkKey = segDesc.ProgramLinkKey,
                    DataFileName = segDesc.DataName ?? "",
                    DataLinkKey = segDesc.DataLinkKey,
                    IsLoaded = false
                };

                // Check if external SEG files exist
                if (segDesc.IsProgramLinked && !string.IsNullOrEmpty(segDesc.ProgramName))
                {
                    string segFilePath = Path.Combine(domFileDir, segDesc.ProgramName + ".seg");
                    linkedInfo.ProgramFileExists = File.Exists(segFilePath);
                }
                if (segDesc.IsDataLinked && !string.IsNullOrEmpty(segDesc.DataName))
                {
                    string segFilePath = Path.Combine(domFileDir, segDesc.DataName + ".seg");
                    linkedInfo.DataFileExists = File.Exists(segFilePath);
                }

                domainInfo.LinkedSegments.Add(linkedInfo);

                // Report linked segment details
                log.AppendLine("───────────────────────────────────────────────");
                log.AppendLine($"LINKED SEGMENT {segNum}:");
                if (segDesc.IsProgramLinked)
                {
                    string progFileName = string.IsNullOrEmpty(segDesc.ProgramName) ? "<UNNAMED>" : segDesc.ProgramName;
                    log.AppendLine($"  PROGRAM -> External file: {progFileName}.seg");
                    log.AppendLine($"             LinkKey: 0x{segDesc.ProgramLinkKey:X8}");
                    log.AppendLine($"             File exists: {linkedInfo.ProgramFileExists}");
                    if (!linkedInfo.ProgramFileExists)
                    {
                        log.AppendLine($"  WARNING: External SEG file not found!");
                        Logger.Dbg($"WARNING: Segment {segNum} (octal {Convert.ToString(segNum, 8)}) PROGRAM is LINKED but SEG file '{progFileName}.seg' NOT FOUND (LinkKey=0x{segDesc.ProgramLinkKey:X8})", Logger.LogLevel.Warning);
                    }
                }
                if (segDesc.IsDataLinked)
                {
                    string dataFileName = string.IsNullOrEmpty(segDesc.DataName) ? "<UNNAMED>" : segDesc.DataName;
                    log.AppendLine($"  DATA    -> External file: {dataFileName}.seg");
                    log.AppendLine($"             LinkKey: 0x{segDesc.DataLinkKey:X8}");
                    log.AppendLine($"             File exists: {linkedInfo.DataFileExists}");
                    if (!linkedInfo.DataFileExists)
                    {
                        log.AppendLine($"  WARNING: External SEG file not found!");
                        Logger.Dbg($"WARNING: Segment {segNum} (octal {Convert.ToString(segNum, 8)}) DATA is LINKED but SEG file '{dataFileName}.seg' NOT FOUND (LinkKey=0x{segDesc.DataLinkKey:X8})", Logger.LogLevel.Warning);
                    }
                }
                log.AppendLine("───────────────────────────────────────────────");

                // DEBUG: Debug.WriteLine($"  Linked Segment {segNum}: PROGRAM={segDesc.ProgramName ?? "N/A"}, DATA={segDesc.DataName ?? "N/A"}");
            }

            // ═════════════════════════════════════════════════════
            // STEP 4.5: VALIDATE LINKED SEGMENT DEPENDENCIES
            // ═════════════════════════════════════════════════════
            // Check if any linked segments have missing files and warn/error
            var missingSegments = new List<string>();
            for (int i = 0; i < domainInfo.LinkedSegments.Count; i++)
            {
                var ls = domainInfo.LinkedSegments[i];
                if (!string.IsNullOrEmpty(ls.ProgramFileName) && !ls.ProgramFileExists)
                {
                    missingSegments.Add($"Segment {ls.SegmentNumber} PROGRAM: {ls.ProgramFileName}.seg");
                }
                if (!string.IsNullOrEmpty(ls.DataFileName) && !ls.DataFileExists)
                {
                    missingSegments.Add($"Segment {ls.SegmentNumber} DATA: {ls.DataFileName}.seg");
                }
            }

            if (missingSegments.Count > 0)
            {
                log.AppendLine("═══════════════════════════════════════════════");
                log.AppendLine("WARNING: MISSING LINKED SEGMENT FILES");
                log.AppendLine("═══════════════════════════════════════════════");
                for (int i = 0; i < missingSegments.Count; i++)
                {
                    log.AppendLine($"  - {missingSegments[i]}");
                }
                log.AppendLine("═══════════════════════════════════════════════");
                log.AppendLine("Execution may fail with PGF (Page Fault) trap when accessing these segments.");
                log.AppendLine("To resolve: load the missing SEG files or rebuild the domain with resolved links.");
                log.AppendLine("═══════════════════════════════════════════════");

                // Store missing segments info in domain metadata for caller to check
                domainInfo.HasMissingLinkedSegments = true;
                domainInfo.MissingLinkedSegmentFiles = missingSegments;

                Logger.Dbg($"WARNING: Domain has {missingSegments.Count} missing linked segment file(s)", Logger.LogLevel.Warning);
            }

            // ═════════════════════════════════════════════════════
            // STEP 5: LOAD EACH SEGMENT
            // ═════════════════════════════════════════════════════

            int segmentCount = 0;
            int linkedCount = 0;

            for (int segNum = 0; segNum < DOMHeader.MAX_SEGMENTS; segNum++)
            {
                var segDesc = domFile.DOMhdr.SegmentDescriptors[segNum];
                if (!segDesc.IsPresent)
                    continue;

                // Calculate total pages needed using HasProgram/HasData which correctly
                // handle linked segments (returns 0 for linked parts).
                // For linked segments: SZ field contains LINKKEY, NOT actual size!
                // HasProgram/HasData return false for linked parts, so we get correct sizes.
                uint programSize = segDesc.HasProgram ? segDesc.ProgramSZ : 0;
                uint dataSize = segDesc.HasData ? segDesc.DataSZ : 0;
                uint programPages = (programSize + (uint)NBPG - 1) / (uint)NBPG;
                uint dataPages = (dataSize + (uint)NBPG - 1) / (uint)NBPG;

                // HONOR THE DATA SEGMENT'S DECLARED MINIMUM PAGES (DataMINP), not just the DSEG
                // file-content size. A DOM data segment's real working extent is MINP pages
                // (ND-860289-2 p.257); the pages between the loaded content and MINP are the
                // program's zeroed BSS / working data. Allocate the extra pages here (they are
                // zeroed by AllocatePhysicalPages) and the DataSZ content is copied over the front
                // below. Only DATA is bumped: PROGRAM's data-copy placement is keyed on the program
                // CONTENT size, so bumping programPages would misplace the DATA part.
                //
                // NOTE - this does NOT cover CONVERT-DOM. That DOM declares DataMINP=0/DataMAXP=0
                // (measured), yet it reads its source domain into a buffer ~984 KB (page ~480) into
                // its own data segment - a working area with NO declared extent at all. A program's
                // undeclared working pages are grown ON FAULT, not pre-sized here: see
                // TryGrowEmulationDataPage (the PS_ASI not-present path in CpuND500.MMU.cs), which
                // does on the emulation lane what real SINTRAN does for a process's working pages.
                // This MINP bump only helps DOMs that actually declare a minimum > their content.
                if (segDesc.HasData && segDesc.DataMINP > dataPages)
                    dataPages = segDesc.DataMINP;

                uint totalPages = programPages + dataPages;

                // Handle linked segments - set up indirect capability with PC_OMC
                if (totalPages == 0 && segDesc.IsLinkedSegment)
                {
                    // DEBUG: Debug.WriteLine($"  Segment {segNum}: LINKED (external SEG file) - setting up indirect capability");

                    // Create indirect capability with PC_OMC flag
                    // This will cause the access to be intercepted by HandleIndirectSegmentCall
                    // Format: PC_IND (0x8000) | PC_OMC (0x4000) | domain (bits 13-5) | segment (bits 4-0)
                    // Point to domain 0, segment number = segNum for identification
                    ushort indirectCapability = (ushort)(PC_IND | PC_OMC | (0 << 5) | (segNum & 0x1F));

                    // Set up program capability if this is a program segment
                    if (segDesc.IsProgramLinked)
                    {
                        pcb.ProgramCapabilities[segNum] = indirectCapability;
                        // DEBUG: // DEBUG: Debug.WriteLine($"    pcb_pc[{segNum}] = 0x{indirectCapability:X4} (indirect+OMC, linked PROGRAM)");
                    }

                    // Set up data capability if this is a data segment
                    if (segDesc.IsDataLinked)
                    {
                        // For data, use indirect capability format
                        // DC doesn't have same indirect format as PC, but we need to mark it somehow
                        // Use a special value that will cause a trap when accessed
                        pcb.DataCapabilities[segNum] = indirectCapability;
                        // DEBUG: // DEBUG: Debug.WriteLine($"    pcb_dc[{segNum}] = 0x{indirectCapability:X4} (indirect+OMC, linked DATA)");
                    }

                    linkedCount++;
                    continue;
                }

                // Skip if nothing to load and not a linked segment
                if (totalPages == 0)
                {
                    // DEBUG: Debug.WriteLine($"  Segment {segNum}: No data to load - skipping");
                    continue;
                }

                segmentCount++;
                // DEBUG: Debug.WriteLine($"  Loading Segment {segNum} ({segDesc.Type}):");

                // Allocate physical memory
                uint basePFN = AllocatePhysicalPages((int)totalPages);
                // DEBUG: // DEBUG: Debug.WriteLine($"    Allocated {totalPages} pages at PFN {basePFN}");

                // Allocate PST entry
                int pstIndex = AllocatePSTEntry();

                // Collected while the mappings are built, then handed to the
                // AllocatedSegment record so UnloadDomain can release them.
                var segmentTablePFNs = new List<uint>();
                var segmentExtraPSTs = new List<int>();

                // Choose indexing mode based on segment size
                // ND-500 segment-relative address (27 bits) = 7-bit L1 + 9-bit L2 + 11-bit offset
                // PS_AZI: 1 page (2KB max)
                // PS_ASI: up to 512 pages (1MB max) - 9 bits for page index
                // PS_ADI: up to 65536 pages (128MB max) - 7 bits L1 + 9 bits L2
                const int MAX_ASI_PAGES = 512;  // 9 bits = 512 entries max for single-level

                if (totalPages == 1)
                {
                    // Single page: use direct mapping (AZI)
                    PST[pstIndex].IndexMode = PS_AZI;
                    PST[pstIndex].PhysicalPFN = basePFN;
                    // DEBUG: // DEBUG: Debug.WriteLine($"    PST[{pstIndex}] -> PFN {basePFN} (AZI - single page)");
                }
                else if (totalPages <= MAX_ASI_PAGES)
                {
                    // 2-512 pages: use single-level paging (ASI) with page table
                    uint pageTablePFN = AllocatePhysicalPages(1);  // Allocate 1 page for page table (512 entries)
                    segmentTablePFNs.Add(pageTablePFN);
                    PST[pstIndex].IndexMode = PS_ASI;
                    PST[pstIndex].PhysicalPFN = pageTablePFN;
                    // DEBUG: // DEBUG: Debug.WriteLine($"    PST[{pstIndex}] -> Page Table at PFN {pageTablePFN} (ASI - {totalPages} pages)");

                    // Build page table: map each virtual page to its physical page
                    uint pageTableAddr = PFNToPhysical(pageTablePFN);
                    for (uint page = 0; page < totalPages; page++)
                    {
                        uint pte = (basePFN + page) | PTE_READONLY;  // page number bits 29-0, bit 31 = read-only
                        Bus.WriteMemory32(pageTableAddr + (page * 4), pte);
                    }
                    // DEBUG: // DEBUG: Debug.WriteLine($"    Created page table: {totalPages} entries mapping to PFN {basePFN}-{basePFN + totalPages - 1}");
                }
                else
                {
                    // >512 pages: use two-level paging (ADI)
                    // L1 table has up to 128 entries (7 bits), each pointing to an L2 table
                    // Each L2 table has up to 512 entries (9 bits)
                    const int L2_ENTRIES = 512;
                    const int L1_ENTRIES = 128;
                    uint l2TablesNeeded = (totalPages + L2_ENTRIES - 1) / L2_ENTRIES;
                    if (l2TablesNeeded > L1_ENTRIES)
                    {
                        throw new InvalidOperationException($"Segment too large: {totalPages} pages exceeds maximum {L1_ENTRIES * L2_ENTRIES} pages");
                    }

                    // Allocate L1 table (1 page)
                    uint l1TablePFN = AllocatePhysicalPages(1);
                    segmentTablePFNs.Add(l1TablePFN);
                    PST[pstIndex].IndexMode = PS_ADI;
                    PST[pstIndex].PhysicalPFN = l1TablePFN;
                    // DEBUG: // DEBUG: Debug.WriteLine($"    PST[{pstIndex}] -> L1 Table at PFN {l1TablePFN} (ADI - {totalPages} pages, {l2TablesNeeded} L2 tables)");

                    uint l1TableAddr = PFNToPhysical(l1TablePFN);
                    uint pageIndex = 0;

                    for (uint l1Idx = 0; l1Idx < l2TablesNeeded; l1Idx++)
                    {
                        // Allocate L2 table for this L1 entry
                        uint l2TablePFN = AllocatePhysicalPages(1);
                        segmentTablePFNs.Add(l2TablePFN);
                        uint l2TableAddr = PFNToPhysical(l2TablePFN);

                        // Write L1 entry pointing to L2 table (bit 31 reserved for L1 entries)
                        uint l1Entry = l2TablePFN | PTE_READONLY;  // page number bits 29-0, bit 31 = read-only
                        Bus.WriteMemory32(l1TableAddr + (l1Idx * 4), l1Entry);

                        // Fill L2 table entries
                        uint pagesInThisL2 = Math.Min(L2_ENTRIES, totalPages - pageIndex);
                        for (uint l2Idx = 0; l2Idx < pagesInThisL2; l2Idx++)
                        {
                            uint pte = (basePFN + pageIndex) | PTE_READONLY;  // page number + read-only bit
                            Bus.WriteMemory32(l2TableAddr + (l2Idx * 4), pte);
                            pageIndex++;
                        }
                    }
                    // DEBUG: // DEBUG: Debug.WriteLine($"    Created ADI tables: {l2TablesNeeded} L2 tables, {totalPages} total pages");
                }
                // Copy segment data to physical memory
                uint physAddr = PFNToPhysical(basePFN);

                // Copy program part (only if segment has actual program data)
                if (segDesc.HasProgram && segDesc.ProgramData != null)
                {
                    CopyToPhysicalMemory(physAddr, segDesc.ProgramData);
                    // DEBUG: // DEBUG: Debug.WriteLine($"    Copied {segDesc.ProgramData.Length} bytes (PROGRAM)");
                }

                // Copy data part (only if segment has actual data)
                if (segDesc.HasData && segDesc.DataData != null)
                {
                    // DATA must be placed at page-aligned address after PROGRAM.
                    // The page tables use PFN which assumes page alignment.
                    // Round programSize up to page boundary for DATA placement.
                    uint alignedProgramSize = (programSize + (uint)NBPG - 1) & ~((uint)NBPG - 1);
                    uint dataPhysAddr = physAddr + alignedProgramSize;
                    CopyToPhysicalMemory(dataPhysAddr, segDesc.DataData);
                    // DEBUG: // DEBUG: Debug.WriteLine($"    Copied {segDesc.DataData.Length} bytes (DATA) at page-aligned offset 0x{alignedProgramSize:X}");
                }

                // ════════════════════════════════════════════════════
                // STEP 6: SETUP CAPABILITIES IN PCB
                // ════════════════════════════════════════════════════

                // For ProgramAndData segments, we need SEPARATE PST entries for program and data
                // because they map to different physical pages:
                // - Program fetches should read from PROG pages (basePFN)
                // - Data reads should read from DATA pages (basePFN + programPages)
                int dataPstIndex = pstIndex;  // Default: same PST for data

                if (segDesc.Type == Helpers.Headers.SegmentType.ProgramAndData && dataPages > 0 && programPages > 0)
                {
                    // Allocate separate PST entry for data
                    dataPstIndex = AllocatePSTEntry();
                    segmentExtraPSTs.Add(dataPstIndex);
                    uint dataBasePFN = basePFN + programPages;

                    // Create page table for data pages only
                    if (dataPages == 1)
                    {
                        PST[dataPstIndex].IndexMode = PS_AZI;
                        PST[dataPstIndex].PhysicalPFN = dataBasePFN;
                    }
                    else if (dataPages <= MAX_ASI_PAGES)
                    {
                        uint dataPageTablePFN = AllocatePhysicalPages(1);
                        segmentTablePFNs.Add(dataPageTablePFN);
                        PST[dataPstIndex].IndexMode = PS_ASI;
                        PST[dataPstIndex].PhysicalPFN = dataPageTablePFN;

                        uint dataPageTableAddr = PFNToPhysical(dataPageTablePFN);
                        for (uint page = 0; page < dataPages; page++)
                        {
                            uint pte = dataBasePFN + page;  // bit 31 clear = writable, for data
                            Bus.WriteMemory32(dataPageTableAddr + (page * 4), pte);
                        }
                    }
                    // DEBUG: // DEBUG: Debug.WriteLine($"    Separate DATA PST[{dataPstIndex}] -> PFN {dataBasePFN} ({dataPages} pages)");
                }

                // Program capability (if segment has code)
                if (segDesc.Type == Helpers.Headers.SegmentType.ProgramOnly ||
                    segDesc.Type == Helpers.Headers.SegmentType.ProgramAndData)
                {
                    pcb.ProgramCapabilities[segNum] = (ushort)(PC_DIR | pstIndex);
                    // DEBUG: // DEBUG: Debug.WriteLine($"    pcb_pc[{segNum}] = 0x{pcb.ProgramCapabilities[segNum]:X4} (direct, PSN={pstIndex})");
                }

                // Data capability (if segment has data)
                if (segDesc.Type == Helpers.Headers.SegmentType.DataOnly ||
                    segDesc.Type == Helpers.Headers.SegmentType.ProgramAndData)
                {
                    // Determine permissions
                    ushort permission = (targetDomain == 0) ? SG_RW : SG_URW;  // Kernel vs User
                    pcb.DataCapabilities[segNum] = (ushort)(dataPstIndex | permission);
                    // DEBUG: // DEBUG: Debug.WriteLine($"    pcb_dc[{segNum}] = 0x{pcb.DataCapabilities[segNum]:X4} (direct, PSN={dataPstIndex}, {(targetDomain == 0 ? "kernel" : "user")} RW)");

                    // FORTRAN-500 and other languages expect DATA at segment 0 addresses (0x00xxxxxx)
                    // even when the DOM file has ProgramAndData in segment 1.
                    // Set up DC[0] to also point to the data portion.
                    if (segNum == 1 && segDesc.Type == Helpers.Headers.SegmentType.ProgramAndData)
                    {
                        pcb.DataCapabilities[0] = (ushort)(dataPstIndex | permission);
                        // DEBUG: // DEBUG: Debug.WriteLine($"    pcb_dc[0] = 0x{pcb.DataCapabilities[0]:X4} (aliased to segment {segNum} DATA for FORTRAN compatibility)");
                    }
                }
                else if (segDesc.Type == Helpers.Headers.SegmentType.ProgramOnly)
                {
                    // ProgramOnly segments need read-only data capability for disassembly/debugging
                    ushort permission = (targetDomain == 0) ? SG_RO : SG_URO;  // Read-only
                    pcb.DataCapabilities[segNum] = (ushort)(pstIndex | permission);
                    // DEBUG: // DEBUG: Debug.WriteLine($"    pcb_dc[{segNum}] = 0x{pcb.DataCapabilities[segNum]:X4} (direct, PSN={pstIndex}, {(targetDomain == 0 ? "kernel" : "user")} R-only)");
                }

                // Track allocated segment for cleanup
                var allocated = new LoadedDomainInfo.AllocatedSegment
                {
                    SegmentNumber = segNum,
                    PSTIndex = pstIndex,
                    BasePFN = basePFN,
                    PageCount = totalPages,
                    Type = segDesc.Type
                };
                allocated.PageTablePFNs.AddRange(segmentTablePFNs);
                allocated.ExtraPSTIndices.AddRange(segmentExtraPSTs);
                domainInfo.Segments.Add(allocated);
            }

            // DEBUG: Debug.WriteLine($"  Loaded {segmentCount} segments, {linkedCount} linked");

            // ═════════════════════════════════════════════════════
            // STEP 6: SETUP INDIRECT SEGMENTS (VIRTUAL SEGMENTS)
            // ═════════════════════════════════════════════════════

            int indirectCount = 0;

            for (int i = 0; i < DOMHeader.MAX_INDIRECT_SEGMENTS; i++)
            {
                var indSeg = domFile.DOMhdr.IndirectSegments[i];
                if (!indSeg.IsUsed)
                    continue;

                indirectCount++;
                // DEBUG: Debug.WriteLine($"  Indirect Segment {i}:");
                // DEBUG: // DEBUG: Debug.WriteLine($"    Logical Segment: {indSeg.LogicalSegmentNumber}");
                // DEBUG: // DEBUG: Debug.WriteLine($"    Target Domain: '{indSeg.SegmentName}'");
                // DEBUG: // DEBUG: Debug.WriteLine($"    LinkKey: 0x{indSeg.LinkKey:X4}");

                // For now, create indirect capability pointing to domain 0, segment 1
                // TODO: Implement domain name resolution to get actual target domain number
                byte targetIndirectDomain = 0;  // PLACEHOLDER

                // Create indirect capability
                // Format: PC_IND | (targetDomain << 5) | targetSegment
                // Pointing to segment 1 of target domain (vector table)
                ushort capability = (ushort)(PC_IND | (targetIndirectDomain << 5) | 1);

                pcb.ProgramCapabilities[indSeg.LogicalSegmentNumber] = capability;
                // DEBUG: // DEBUG: Debug.WriteLine($"    pcb_pc[{indSeg.LogicalSegmentNumber}] = 0x{capability:X4} (indirect → D{targetIndirectDomain}, S1)");
            }

            if (indirectCount > 0)
                // DEBUG: Debug.WriteLine($"  Setup {indirectCount} indirect segments (domain name resolution not yet implemented)");

                // ═════════════════════════════════════════════════════
                // STEP 7: SET ENTRY POINT AND OPTIONALLY START
                // ═════════════════════════════════════════════════════

                Logger.Log($"[LoadDOMFile] autoStart={autoStart}", Logger.LogLevel.Machine);
            if (autoStart)
            {
                uint entryPoint = domFile.DOMhdr.common.STADDR;
                Logger.Log($"[LoadDOMFile] Setting PC to 0x{entryPoint:X8}", Logger.LogLevel.Machine);
                regs.PC = entryPoint;
                Logger.Log($"[LoadDOMFile] After set, regs.PC=0x{regs.PC:X8}", Logger.LogLevel.Machine);
                regs.CAD = targetDomain;
                regs.CED = targetDomain;
                regs.TOS = pcb.TopOfStack;

                // DEBUG: Debug.WriteLine($"  Auto-start enabled:");
                // DEBUG: // DEBUG: Debug.WriteLine($"    PC = 0x{regs.PC:X8}");
                // DEBUG: // DEBUG: Debug.WriteLine($"    CAD/CED = {targetDomain}");

                // Enable MMU if not already enabled
                if (!programMMUEnabled || !dataMMUEnabled)
                {
                    EnableMMU();
                    // DEBUG: // DEBUG: Debug.WriteLine($"    MMU enabled");
                }
            }

            // ═════════════════════════════════════════════════════
            // STEP 7.5: SETUP SINTRAN SEGMENT 31 FOR MON CALLS
            // ═════════════════════════════════════════════════════
            // Segment 31 (0xF8xxxxxx) is reserved for SINTRAN MON calls.
            // When PC_IND is set, CALL/CALLG to segment 31 triggers MON handling.
            // Capability format: PC_IND (0x8000) | target_segment (31 = 0x1F)
            // Result: 0x801F

#if SINTRAN_EMULATION
            ushort sintranCapability = (ushort)(PC_IND | 31);  // 0x8000 | 0x1F = 0x801F
            pcb.ProgramCapabilities[31] = sintranCapability;
            // DEBUG: Debug.WriteLine($"  SINTRAN: pcb_pc[31] = 0x{sintranCapability:X4} (indirect, MON call interception)");
#endif

            // ═════════════════════════════════════════════════════
            // STEP 8: STORE DOMAIN METADATA
            // ═════════════════════════════════════════════════════

            loadedDomains[targetDomain] = domainInfo;

            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
            Logger.Log($"DOM file loaded successfully into domain {targetDomain}", Logger.LogLevel.Machine);
            // DEBUG: Debug.WriteLine($"  Name: {domainInfo.DomainName}");
            // DEBUG: Debug.WriteLine($"  Segments: {segmentCount}");
            // DEBUG: Debug.WriteLine($"  Linked Segments: {domainInfo.LinkedSegments.Count}");
            // DEBUG: Debug.WriteLine($"  Indirect: {indirectCount}");
            // DEBUG: Debug.WriteLine($"  Entry: 0x{domFile.DOMhdr.common.STADDR:X8}");
            if (domainInfo.LinkedSegments.Count > 0)
            {
                // DEBUG: Debug.WriteLine("  Linked Segment Dependencies:");
                for (int i = 0; i < domainInfo.LinkedSegments.Count; i++)
                {
                    var ls = domainInfo.LinkedSegments[i];
                    // DEBUG: // DEBUG: Debug.WriteLine($"    Segment {ls.SegmentNumber}: PROG={ls.ProgramFileName ?? "N/A"} (exists:{ls.ProgramFileExists}), DATA={ls.DataFileName ?? "N/A"} (exists:{ls.DataFileExists})");
                }
            }
            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
            Logger.Dbg($"Domain {targetDomain} loaded: {domainInfo.Segments.Count} segments, {domainInfo.LinkedSegments.Count} linked");
            // Store the load log
            string loadLog = log.ToString();
            domainInfo.LoadLog = loadLog;

            Logger.Log($"[LoadDOMFile] END: regs.PC=0x{regs.PC:X8}", Logger.LogLevel.Machine);
            return loadLog;
        }

        /// <summary>
        /// Unload domain and free all resources (PST entries, physical pages, PCB)
        /// </summary>
        /// <param name="domain">Domain number to unload (1-255)</param>
        public void UnloadDomain(byte domain)
        {
            if (domain >= MAXDOM)
                throw new ArgumentException($"Invalid domain: {domain}");

            if (domain == 0)
                throw new InvalidOperationException("Cannot unload kernel domain (0)");

            var domainInfo = loadedDomains[domain];
            if (domainInfo == null || !domainInfo.IsLoaded)
            {
                Logger.Dbg($"Domain {domain} is not loaded");
                return;
            }

            Logger.Dbg($"Unloading Domain {domain}: {domainInfo.DomainName}");

            // Free all allocated resources
            for (int i = 0; i < domainInfo.Segments.Count; i++)
            {
                var seg = domainInfo.Segments[i];

                // Free PST entries - the segment's own, plus the second one a
                // ProgramAndData segment takes for its DATA half.
                FreePSTEntry(seg.PSTIndex);
                foreach (int extra in seg.ExtraPSTIndices)
                    FreePSTEntry(extra);

                // Free physical pages
                FreePhysicalPages(seg.BasePFN, (int)seg.PageCount);

                // Free the pages holding this segment's page tables. Without this
                // every load/unload cycle lost one page per table permanently -
                // they are reachable only through the PST entry just cleared.
                foreach (uint tablePFN in seg.PageTablePFNs)
                    FreePhysicalPages(tablePFN, 1);

                Logger.Dbg($"  Freed Segment {seg.SegmentNumber}: PST[{seg.PSTIndex}], PFN {seg.BasePFN} ({seg.PageCount} pages), {seg.PageTablePFNs.Count} page-table page(s)");
            }

            // Clear PCB
            ProcessControlBlock pcb = PCBTable[domain];
            for (int i = 0; i < MAXSEG; i++)
            {
                pcb.ProgramCapabilities[i] = 0;
                pcb.DataCapabilities[i] = 0;
            }

            // Mark domain as free
            domainsInUse[domain] = false;
            loadedDomains[domain] = null;

            Logger.Dbg($"✓ Domain {domain} unloaded");
        }

        /// <summary>
        /// Get array of all loaded domains
        /// </summary>
        public LoadedDomainInfo[] GetLoadedDomains()
        {
            // Return the full array so callers can access by domain number
            return loadedDomains;
        }

        /// <summary>
        /// Print table of all loaded domains to console
        /// </summary>
        public void ListDomains()
        {
            Logger.Dbg("════════════════════════════════════════════════════════════════════════════════");
            Logger.Dbg($"  LOADED DOMAINS (Active: {regs.CAD})");
            Logger.Dbg("════════════════════════════════════════════════════════════════════════════════");

            bool anyLoaded = false;
            for (int i = 0; i < MAXDOM; i++)
            {
                var info = loadedDomains[i];
                if (info == null || !info.IsLoaded)
                    continue;

                anyLoaded = true;
                string activeMarker = (i == regs.CAD) ? "*" : " ";
                Logger.Dbg($"  {activeMarker}Domain {info.DomainNumber,3}: {info.DomainName,-20} Entry: 0x{info.EntryPoint:X8}  Segments: {info.Segments.Count}");
            }

            if (!anyLoaded)
                Logger.Dbg("  (No domains loaded)");

            Logger.Dbg("════════════════════════════════════════════════════════════════════════════════");
        }

        /// <summary>
        /// Switch CPU context to a loaded domain (for debugging/testing)
        /// Sets CAD, CED, PC to the domain's entry point, and enables MMU
        /// </summary>
        /// <param name="domain">Domain number to switch to (0-255)</param>
        public void SwitchToDomain(byte domain)
        {
            if (domain >= MAXDOM)
                throw new ArgumentException($"Invalid domain: {domain}");

            var domainInfo = loadedDomains[domain];
            if (domainInfo == null || !domainInfo.IsLoaded)
                throw new InvalidOperationException($"Domain {domain} is not loaded");

            // Set CPU context to target domain
            regs.CAD = domain;
            regs.CED = domain;
            regs.PC = domainInfo.EntryPoint;

            // Set trap handler and stack from PCB
            if (PCBTable != null && domain < MAXDOM)
            {
                ProcessControlBlock pcb = PCBTable[domain];
                regs.THA = pcb.TrapHandlerAddress;
                regs.TOS = pcb.TopOfStack;
            }

            // Enable MMU if not already enabled
            if (!programMMUEnabled || !dataMMUEnabled)
            {
                EnableMMU();
            }

            Logger.Dbg($"✓ Switched to domain {domain}");
            Logger.Dbg($"  CAD/CED = {domain}");
            Logger.Dbg($"  PC      = 0x{regs.PC:X8}");
            Logger.Dbg($"  THA     = 0x{regs.THA:X8}");
        }
    }
}
