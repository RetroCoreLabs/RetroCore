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
    /// <summary>
    /// ND-500 Program Loader - Load PSEG/DSEG and a.out files with MMU bootstrap
    ///
    /// This partial class extends CpuND500 with complete program loading capabilities:
    /// - Raw PSEG/DSEG binary segment loading
    /// - a.out executable file loading (magic 0x0109 - ND-500 format)
    /// - Kernel domain (Domain 0) bootstrap with automatic MMU initialization
    /// - User program loading (Domain 1-255) with isolation
    /// - Physical page allocation and tracking
    /// - Domain allocation and tracking
    /// - BSS segment allocation and zeroing
    /// - Support for both direct (PS_AZI) and paging (PS_ASI/PS_ADI) modes
    ///
    /// Usage:
    ///   // Kernel loading (auto-initializes MMU)
    ///   cpu.LoadKernelSegments("vmunix.pseg", "vmunix.dseg");
    ///
    ///   // User program loading
    ///   int domain = cpu.AllocateDomain();
    ///   cpu.LoadUserSegments("program.pseg", "program.dseg", (byte)domain);
    ///
    /// Reference: E:\Dev\Repos\Ronny\RetroCore\Emulated.HW\ND\CPU\ND500\spec\ND500_LOADING_SCENARIOS_ANALYSIS.md
    /// </summary>
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // PHYSICAL MEMORY MANAGEMENT
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Free physical page frames available for allocation
        /// Tracked as page frame numbers (PFN), where PFN * 2048 = physical byte address
        /// </summary>
        private List<uint> freePageFrames = new List<uint>();

        /// <summary>
        /// Total physical memory size in bytes
        /// </summary>
        private uint totalPhysicalMemorySize = 16 * 1024 * 1024;  // Default: 16MB

        /// <summary>
        /// Next free page frame number for initial allocation
        /// Start at page 300 to leave room for:
        ///   - Pages 0-24: Reserved for bootloader
        ///   - Pages 25-40: PST (Physical Segment Table) - 32KB = 16 pages
        ///   - Pages 41-72: PCB table - 64KB = 32 pages
        ///   - Pages 73-299: Other system structures
        /// </summary>
        private uint nextFreePFN = 300;

        /// <summary>
        /// Initialize physical memory page tracking
        /// Called automatically during MMU initialization
        /// </summary>
        private void InitializePhysicalMemory()
        {
            uint totalPages = totalPhysicalMemorySize / (uint)NBPG;  // Total 2KB pages

            freePageFrames.Clear();

            // Add all pages from nextFreePFN to end of memory
            for (uint pfn = nextFreePFN; pfn < totalPages; pfn++)
            {
                freePageFrames.Add(pfn);
            }

            Logger.Log($"ND-500: Initialized {freePageFrames.Count} free pages ({freePageFrames.Count * 2}KB available)", Logger.LogLevel.Machine);

            // Initialize PST entry tracking
            InitializePSTTracking();
        }

        /// <summary>
        /// Allocate contiguous physical pages
        /// ND-500 has EXACTLY 16MB physical memory (8192 pages of 2KB each)
        /// Virtual addresses can be much larger via MMU, but physical RAM is fixed
        /// Unless AllowMemoryExpansion is enabled for development/testing
        /// </summary>
        /// <param name="count">Number of 2KB pages to allocate</param>
        /// <param name="zero">
        /// Clear the pages before handing them out (default). Physical memory is
        /// only zeroed at power-on, so a page that has been freed and reused still
        /// holds the previous owner's bytes. That matters most for PAGE TABLES:
        /// PTE validity here is "PFN != 0" (PageTableEntry.IsValid) with no length
        /// check in the walk, so leftover words after the last real entry are not
        /// merely confusing - the MMU MAPS them, and an access past a segment's
        /// mapped pages silently lands on an unrelated frame instead of faulting.
        /// Pass false only when the caller overwrites every byte it will read.
        /// </param>
        /// <returns>Physical page frame number (PFN) of first page</returns>
        /// <exception cref="OutOfMemoryException">If insufficient pages available</exception>
        public uint AllocatePhysicalPages(int count, bool zero = true)
        {
            if (count <= 0)
                throw new ArgumentException($"Invalid page count: {count}");

            // Try to expand memory if needed and allowed
            if (freePageFrames.Count < count)
            {
                if (AllowMemoryExpansion)
                {
                    // Calculate how much to expand (round up to 16MB increments)
                    uint pagesNeeded = (uint)(count - freePageFrames.Count);
                    uint bytesNeeded = pagesNeeded * (uint)NBPG;
                    uint mbNeeded = ((bytesNeeded + (16 * 1024 * 1024 - 1)) / (16 * 1024 * 1024)) * 16;

                    Logger.Dbg($"ND-500: Out of memory - need {count} pages, have {freePageFrames.Count}");
                    ExpandPhysicalMemory(mbNeeded);
                }

                // Check again after potential expansion
                if (freePageFrames.Count < count)
                {
                    throw new OutOfMemoryException(
                        $"ND-500: Out of physical memory! Need {count} pages ({count * NBPG / 1024}KB), " +
                        $"have {freePageFrames.Count} pages ({freePageFrames.Count * NBPG / 1024}KB) available. " +
                        $"Physical memory is limited to {totalPhysicalMemorySize / 1024 / 1024}MB." +
                        (AllowMemoryExpansion ? $" (expansion enabled, max {MaxExpandedMemorySize / 1024 / 1024}MB)" : " Set AllowMemoryExpansion=true for testing."));
                }
            }

            // Take first available page as base
            uint basePFN = freePageFrames[0];

            // Remove allocated pages from free list
            for (int i = 0; i < count; i++)
            {
                freePageFrames.RemoveAt(0);
            }

            if (zero)
            {
                uint start = PFNToPhysical(basePFN);
                uint end = start + (uint)count * (uint)NBPG;
                for (uint a = start; a < end; a += 4)
                    SystemBus.WriteMemory32(a, 0);
            }

            Logger.Log($"ND-500: Allocated {count} pages starting at PFN {basePFN} (physical 0x{basePFN << 11:X8})", Logger.LogLevel.Machine);

            return basePFN;
        }

        /// <summary>
        /// Free physical pages back to pool
        /// </summary>
        /// <param name="basePFN">Starting page frame number</param>
        /// <param name="count">Number of pages to free</param>
        public void FreePhysicalPages(uint basePFN, int count)
        {
            if (count <= 0)
                return;

            // Add pages back to free list (in order)
            for (int i = 0; i < count; i++)
            {
                uint pfn = basePFN + (uint)i;
                if (!freePageFrames.Contains(pfn))
                    freePageFrames.Add(pfn);
            }

            // Sort to maintain order
            freePageFrames.Sort();

            Logger.Log($"ND-500: Freed {count} pages starting at PFN {basePFN}", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Allow memory expansion beyond 16MB for development/testing purposes.
        /// Real ND-500 has exactly 16MB physical RAM.
        /// Default: false (authentic behavior)
        /// </summary>
        public bool AllowMemoryExpansion { get; set; } = false;

        /// <summary>
        /// Maximum physical memory size when expansion is enabled (in bytes).
        /// Default: 256MB (enough for most testing scenarios)
        /// </summary>
        public uint MaxExpandedMemorySize { get; set; } = 256 * 1024 * 1024;

        /// <summary>
        /// Expand physical memory by adding more pages.
        /// Only works when AllowMemoryExpansion is enabled.
        /// </summary>
        /// <param name="additionalMB">Additional memory in MB (default: 16MB)</param>
        /// <returns>True if expansion succeeded, false if at limit</returns>
        private bool ExpandPhysicalMemory(uint additionalMB = 16)
        {
            if (!AllowMemoryExpansion)
                return false;

            uint oldSize = totalPhysicalMemorySize;
            uint requestedSize = oldSize + (additionalMB * 1024 * 1024);

            // Cap at maximum allowed
            if (requestedSize > MaxExpandedMemorySize)
            {
                requestedSize = MaxExpandedMemorySize;
                if (requestedSize <= oldSize)
                    return false;  // Already at max
            }

            uint oldPages = oldSize / (uint)NBPG;
            totalPhysicalMemorySize = requestedSize;
            uint newPages = totalPhysicalMemorySize / (uint)NBPG;

            // Add new pages to free list
            for (uint pfn = oldPages; pfn < newPages; pfn++)
            {
                freePageFrames.Add(pfn);
            }

            Logger.Dbg($"ND-500: Expanded memory {oldSize / 1024 / 1024}MB → {totalPhysicalMemorySize / 1024 / 1024}MB (+{newPages - oldPages} pages)");
            //// DEBUG: Debug.WriteLine($"  Free pages: {freePageFrames.Count} ({freePageFrames.Count * 2}KB available)");
            return true;
        }

        /// <summary>
        /// Get physical byte address from page frame number
        /// </summary>
        /// <param name="pfn">Page frame number</param>
        /// <returns>Physical byte address</returns>
        private uint PFNToPhysical(uint pfn)
        {
            return pfn << PGSHIFT;  // PFN * 2048
        }

        /// <summary>
        /// Get page frame number from physical byte address
        /// </summary>
        /// <param name="physicalAddr">Physical byte address</param>
        /// <returns>Page frame number</returns>
        private uint PhysicalToPFN(uint physicalAddr)
        {
            return physicalAddr >> PGSHIFT;  // physicalAddr / 2048
        }

        // ═══════════════════════════════════════════════════════
        // DOMAIN MANAGEMENT
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Track which domains are currently in use
        /// Domain 0 (kernel) is always in use
        /// Domains 1-255 available for user programs
        /// </summary>
        private bool[] domainsInUse = new bool[MAXDOM];  // 256 domains

        /// <summary>
        /// Initialize domain tracking
        /// Called automatically during MMU initialization
        /// </summary>
        private void InitializeDomainTracking()
        {
            // Clear all
            for (int i = 0; i < MAXDOM; i++)
            {
                domainsInUse[i] = false;
            }

            // Mark domain 0 (kernel) as in use
            domainsInUse[0] = true;

            Logger.Log("ND-500: Domain tracking initialized (Domain 0 reserved for kernel)", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Allocate next available domain for user program
        /// Automatically finds first free domain from 1-255
        /// </summary>
        /// <returns>Allocated domain number (1-255)</returns>
        /// <exception cref="InvalidOperationException">If no free domains available</exception>
        public int AllocateDomain()
        {
            // Search domains 1-255 (skip 0 = kernel)
            for (int domain = 1; domain < MAXDOM; domain++)
            {
                if (!domainsInUse[domain])
                {
                    domainsInUse[domain] = true;
                    Logger.Log($"ND-500: Allocated domain {domain}", Logger.LogLevel.Machine);
                    return domain;
                }
            }

            throw new InvalidOperationException(
                "No free domains available. All 255 user domains are in use. " +
                "Free a domain before allocating more.");
        }

        /// <summary>
        /// Free domain for reuse
        /// </summary>
        /// <param name="domain">Domain number to free (1-255)</param>
        /// <exception cref="ArgumentException">If trying to free domain 0 (kernel)</exception>
        public void FreeDomain(byte domain)
        {
            if (domain == 0)
                throw new ArgumentException("Cannot free domain 0 (kernel)");

            if (domain >= MAXDOM)
                throw new ArgumentException($"Invalid domain number: {domain}");

            domainsInUse[domain] = false;
            Logger.Log($"ND-500: Freed domain {domain}", Logger.LogLevel.Machine);
        }

        // ═══════════════════════════════════════════════════════
        // DOMAIN METADATA TRACKING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Metadata for a loaded domain
        /// Tracks all allocated resources for proper cleanup
        /// </summary>
        public class LoadedDomainInfo
        {
            public byte DomainNumber { get; set; }
            public string DomainName { get; set; } = "";
            public bool IsLoaded { get; set; }
            public uint EntryPoint { get; set; }
            public uint TrapHandler { get; set; }

            // Track allocated resources for cleanup
            public List<AllocatedSegment> Segments { get; set; } = new List<AllocatedSegment>();

            // Track linked segments (external SEG file references)
            public List<LinkedSegmentInfo> LinkedSegments { get; set; } = new List<LinkedSegmentInfo>();

            // Track missing linked segment files - execution will fail with PGF trap if these segments are accessed
            public bool HasMissingLinkedSegments { get; set; } = false;
            public List<string> MissingLinkedSegmentFiles { get; set; } = new List<string>();

            // Store loading log for debugging
            public string LoadLog { get; set; } = "";

            public class AllocatedSegment
            {
                public int SegmentNumber { get; set; }
                public int PSTIndex { get; set; }
                public uint BasePFN { get; set; }
                public uint PageCount { get; set; }
                public Helpers.Headers.SegmentType Type { get; set; }

                /// <summary>
                /// Every page allocated to hold a page table for this segment
                /// (PS_ASI table, or the PS_ADI L1 plus each L2). They are reachable
                /// only through PST[..].PhysicalPFN, so unless they are recorded here
                /// UnloadDomain cannot give them back and each load/unload cycle
                /// permanently loses one page per table.
                /// </summary>
                public List<uint> PageTablePFNs { get; } = new List<uint>();

                /// <summary>
                /// PST entries beyond PSTIndex that belong to this segment - a
                /// ProgramAndData segment takes a second one for its DATA half.
                /// </summary>
                public List<int> ExtraPSTIndices { get; } = new List<int>();
            }

            /// <summary>
            /// Information about a linked segment that references an external SEG file
            /// </summary>
            public class LinkedSegmentInfo
            {
                public int SegmentNumber { get; set; }
                public string ProgramFileName { get; set; } = "";
                public uint ProgramLinkKey { get; set; }
                public bool ProgramFileExists { get; set; }
                public string DataFileName { get; set; } = "";
                public uint DataLinkKey { get; set; }
                public bool DataFileExists { get; set; }
                public bool IsLoaded { get; set; }  // True if external SEG file has been loaded
            }
        }

        /// <summary>
        /// Track loaded domains (256 entries - one per domain)
        /// </summary>
        private LoadedDomainInfo[] loadedDomains = new LoadedDomainInfo[MAXDOM];

        /// <summary>
        /// Find domain by name
        /// </summary>
        /// <param name="domainName">Domain name to search for</param>
        /// <returns>Domain number if found, -1 if not found</returns>
        public int FindDomainByName(string domainName)
        {
            if (string.IsNullOrEmpty(domainName))
                return -1;

            for (int i = 0; i < MAXDOM; i++)
            {
                if (loadedDomains[i] != null &&
                    loadedDomains[i].IsLoaded &&
                    loadedDomains[i].DomainName.Equals(domainName, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Check if a segment in a domain is a linked segment that has not been loaded.
        /// </summary>
        /// <param name="domain">Domain number</param>
        /// <param name="segmentNumber">Segment number (0-31)</param>
        /// <param name="linkedInfo">Output: information about the linked segment, or null if not linked/already loaded</param>
        /// <returns>True if the segment is linked and NOT loaded (access should fail)</returns>
        public bool IsUnloadedLinkedSegment(uint domain, uint segmentNumber, out LoadedDomainInfo.LinkedSegmentInfo linkedInfo)
        {
            linkedInfo = null;

            if (domain >= MAXDOM || loadedDomains[domain] == null || !loadedDomains[domain].IsLoaded)
                return false;

            var domainInfo = loadedDomains[domain];

            // Check if this segment is in the linked segments list
            for (int i = 0; i < domainInfo.LinkedSegments.Count; i++)
            {
                var ls = domainInfo.LinkedSegments[i];
                if (ls.SegmentNumber == segmentNumber)
                {
                    // Found a linked segment entry
                    if (!ls.IsLoaded)
                    {
                        // Linked but NOT loaded - this is an error
                        linkedInfo = ls;
                        return true;
                    }
                    // Linked AND loaded - OK
                    return false;
                }
            }

            // Not a linked segment
            return false;
        }

        // ═══════════════════════════════════════════════════════
        // PST ENTRY MANAGEMENT
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Free PST entries available for allocation
        /// PST entries 0-12 are reserved for system use (FIRST_PHYS_SEG)
        /// PST entries 13-8191 are available for user allocation
        /// </summary>
        private List<int> freePSTEntries = new List<int>();

        /// <summary>
        /// Initialize PST entry tracking
        /// Called automatically during physical memory initialization
        /// </summary>
        private void InitializePSTTracking()
        {
            freePSTEntries.Clear();

            // Add all PST entries from FIRST_PHYS_SEG (13) to MAX_PST (8192)
            for (int i = FIRST_PHYS_SEG; i < MAX_PST; i++)
            {
                freePSTEntries.Add(i);
            }

            Logger.Log($"ND-500: Initialized {freePSTEntries.Count} free PST entries (indices {FIRST_PHYS_SEG}-{MAX_PST - 1})", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Allocate next available PST entry
        /// </summary>
        /// <returns>PST index (13-8191)</returns>
        /// <exception cref="OutOfMemoryException">If no free PST entries available</exception>
        public int AllocatePSTEntry()
        {
            if (freePSTEntries.Count == 0)
            {
                throw new OutOfMemoryException(
                    "No free PST entries available. All 8179 user PST entries are in use. " +
                    "Free PST entries before allocating more.");
            }

            int pstIndex = freePSTEntries[0];
            freePSTEntries.RemoveAt(0);

            Logger.Log($"ND-500: Allocated PST entry {pstIndex}", Logger.LogLevel.Machine);

            return pstIndex;
        }

        /// <summary>
        /// Free PST entry for reuse
        /// </summary>
        /// <param name="pstIndex">PST index to free (13-8191)</param>
        /// <exception cref="ArgumentException">If trying to free reserved system PST entry</exception>
        public void FreePSTEntry(int pstIndex)
        {
            if (pstIndex < FIRST_PHYS_SEG)
                throw new ArgumentException($"Cannot free reserved PST entry {pstIndex} (entries 0-{FIRST_PHYS_SEG - 1} are system reserved)");

            if (pstIndex >= MAX_PST)
                throw new ArgumentException($"Invalid PST index: {pstIndex}. Must be < {MAX_PST}");

            if (!freePSTEntries.Contains(pstIndex))
            {
                freePSTEntries.Add(pstIndex);
                Logger.Log($"ND-500: Freed PST entry {pstIndex}", Logger.LogLevel.Machine);
            }
        }

        // ═══════════════════════════════════════════════════════
        // RAW PSEG/DSEG LOADING (Physical Memory)
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load raw PSEG file into physical memory
        ///
        /// This is a low-level method that loads raw binary data directly to physical memory
        /// without MMU configuration. Use higher-level methods (LoadKernelSegments, LoadUserSegments)
        /// for complete loading with MMU setup.
        ///
        /// PSEG (Program Segment) files contain executable machine code extracted from a.out files.
        /// They have no header (magic 0x0000) and are pure binary.
        /// </summary>
        /// <param name="filename">Path to .pseg file</param>
        /// <returns>Physical page frame number where segment was loaded</returns>
        /// <exception cref="FileNotFoundException">If file not found</exception>
        /// <exception cref="OutOfMemoryException">If insufficient physical memory</exception>
        private uint LoadPSEGToPhysical(string filename)
        {
            if (!File.Exists(filename))
                throw new FileNotFoundException($"PSEG file not found: {filename}");

            byte[] psegData = File.ReadAllBytes(filename);

            // Calculate pages needed (round up)
            int pagesNeeded = (psegData.Length + NBPG - 1) / NBPG;

            // Allocate physical pages
            uint basePFN = AllocatePhysicalPages(pagesNeeded);
            uint physicalAddr = PFNToPhysical(basePFN);

            // Write to physical memory via SystemBus
            for (int i = 0; i < psegData.Length; i++)
            {
                SystemBus.WriteMemory(physicalAddr + (uint)i, psegData[i]);
            }

            Logger.Log($"ND-500: Loaded PSEG {Path.GetFileName(filename)} ({psegData.Length} bytes) to PFN {basePFN}", Logger.LogLevel.Machine);

            return basePFN;
        }

        /// <summary>
        /// Load raw DSEG file into physical memory
        ///
        /// DSEG (Data Segment) files contain initialized global/static variables.
        /// Like PSEG, they have no header and are pure binary data.
        /// </summary>
        /// <param name="filename">Path to .dseg file</param>
        /// <returns>Physical page frame number where segment was loaded</returns>
        /// <exception cref="FileNotFoundException">If file not found</exception>
        /// <exception cref="OutOfMemoryException">If insufficient physical memory</exception>
        private uint LoadDSEGToPhysical(string filename)
        {
            if (!File.Exists(filename))
                throw new FileNotFoundException($"DSEG file not found: {filename}");

            byte[] dsegData = File.ReadAllBytes(filename);

            // Calculate pages needed (round up)
            int pagesNeeded = (dsegData.Length + NBPG - 1) / NBPG;

            // Allocate physical pages
            uint basePFN = AllocatePhysicalPages(pagesNeeded);
            uint physicalAddr = PFNToPhysical(basePFN);

            // Write to physical memory via SystemBus
            for (int i = 0; i < dsegData.Length; i++)
            {
                SystemBus.WriteMemory(physicalAddr + (uint)i, dsegData[i]);
            }

            Logger.Log($"ND-500: Loaded DSEG {Path.GetFileName(filename)} ({dsegData.Length} bytes) to PFN {basePFN}", Logger.LogLevel.Machine);

            return basePFN;
        }

        // ═══════════════════════════════════════════════════════
        // KERNEL DOMAIN (Domain 0) LOADING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load kernel PSEG and DSEG files and bootstrap Domain 0
        ///
        /// This is the primary method for loading the ND-500 kernel (vmunix.pseg/vmunix.dseg).
        /// It performs complete initialization:
        ///
        /// 1. Auto-initializes MMU if not already done (PST, PCB tables)
        /// 2. Loads PSEG (kernel code) to physical memory
        /// 3. Loads DSEG (kernel data) to physical memory
        /// 4. Allocates kernel stack
        /// 5. Sets up PST entries with direct mapping (PS_AZI)
        /// 6. Configures Domain 0 PCB with full kernel capabilities
        /// 7. Enables MMU
        /// 8. Sets PC to kernel entry point (0x08000004)
        ///
        /// After this call, the kernel is loaded and ready to execute.
        /// Virtual addresses are active and MMU translation is enabled.
        /// </summary>
        /// <param name="psegFile">Path to kernel PSEG file (e.g., "vmunix.pseg")</param>
        /// <param name="dsegFile">Path to kernel DSEG file (e.g., "vmunix.dseg")</param>
        /// <param name="textBase">Virtual base address for kernel text (default: 0x08000000)</param>
        /// <param name="dataBase">Virtual base address for kernel data (default: 0x00000000)</param>
        /// <exception cref="FileNotFoundException">If PSEG or DSEG file not found</exception>
        /// <exception cref="OutOfMemoryException">If insufficient physical memory</exception>
        public void LoadKernelSegments(string psegFile, string dsegFile,
                                       uint textBase = 0x08000000, uint dataBase = 0x00000000)
        {
            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
            Logger.Log("ND-500: Loading kernel segments", Logger.LogLevel.Machine);
            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");

            // Auto-initialize MMU if not already done
            if (PST == null)
            {
                Logger.Log("ND-500: MMU not initialized - initializing now", Logger.LogLevel.Machine);
                InitializeMMU();
                InitializePhysicalMemory();
                InitializeDomainTracking();
            }

            // Load segments to physical memory
            uint psegPFN = LoadPSEGToPhysical(psegFile);
            uint dsegPFN = LoadDSEGToPhysical(dsegFile);

            // Allocate kernel stack (64KB = 32 pages)
            uint stackPFN = AllocatePhysicalPages(32);
            Logger.Log($"ND-500: Allocated kernel stack at PFN {stackPFN}", Logger.LogLevel.Machine);

            // Bootstrap kernel domain with loaded segments
            BootstrapKernelDomain(psegPFN, dsegPFN, stackPFN);

            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
            Logger.Log("ND-500: Kernel loading complete", Logger.LogLevel.Machine);
            // DEBUG: Debug.WriteLine($"  Text virtual: 0x{textBase:X8} → Physical PFN {psegPFN}");
            // DEBUG: Debug.WriteLine($"  Data virtual: 0x{dataBase:X8} → Physical PFN {dsegPFN}");
            // DEBUG: Debug.WriteLine($"  Stack virtual: 0xE8000000 → Physical PFN {stackPFN}");
            // DEBUG: Debug.WriteLine($"  Entry point: 0x{regs.PC:X8}");
            // DEBUG: Debug.WriteLine($"  MMU: Enabled, Domain: 0");
            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
        }

        /// <summary>
        /// Bootstrap kernel domain (Domain 0) with loaded segments
        ///
        /// Sets up MMU structures for kernel:
        /// 1. Allocates PST indices for kernel segments (using first_phys_seg + offsets)
        /// 2. Creates PST entries with direct mapping (PS_AZI)
        /// 3. Configures Domain 0 PCB capabilities:
        ///    - Full access to kernel text/data/stack
        ///    - Access to PST and PCB tables (can modify MMU)
        ///    - Privileged mode enabled
        /// 4. Enables MMU
        /// 5. Sets registers (PC, CAD)
        ///
        /// Reference: ND500_MMU_SPECIFICATION.md - Bootloader Initialization Phase
        /// </summary>
        /// <param name="psegPFN">Physical page frame number of loaded kernel text</param>
        /// <param name="dsegPFN">Physical page frame number of loaded kernel data</param>
        /// <param name="stackPFN">Physical page frame number of kernel stack</param>
        private void BootstrapKernelDomain(uint psegPFN, uint dsegPFN, uint stackPFN)
        {
            Logger.Log("ND-500: Bootstrapping kernel domain (Domain 0)", Logger.LogLevel.Machine);

            // Calculate first_phys_seg base (standard ND-500 convention)
            // This is the base PSN index for kernel segments
            uint first_phys_seg = 1000;

            // Store first_phys_seg in PST[FIRST_PHYS_SEG] so kernel can read it
            PST[FIRST_PHYS_SEG].IndexMode = PS_AZI;
            PST[FIRST_PHYS_SEG].PhysicalPFN = first_phys_seg;

            // Calculate PST indices for kernel segments
            int textindex = (int)(first_phys_seg + TEXTINDEX);    // 1001
            int dataindex = (int)(first_phys_seg + DATAINDEX);    // 1002
            int stackindex = (int)(first_phys_seg + STACKINDEX);  // 1003
            int pstindex = (int)(first_phys_seg + PSTINDEX);      // 1004
            int psindex = (int)(first_phys_seg + PSINDEX);        // 1007

            Logger.Log($"ND-500: PST indices: text={textindex}, data={dataindex}, stack={stackindex}", Logger.LogLevel.Machine);

            // Setup PST entries for kernel text (direct mapping)
            PST[textindex].IndexMode = PS_AZI;  // Direct - no paging
            PST[textindex].PhysicalPFN = psegPFN;

            // Setup PST entries for kernel data (direct mapping)
            PST[dataindex].IndexMode = PS_AZI;
            PST[dataindex].PhysicalPFN = dsegPFN;

            // Setup PST entry for kernel stack (direct mapping)
            PST[stackindex].IndexMode = PS_AZI;
            PST[stackindex].PhysicalPFN = stackPFN;

            // Setup PST entry for PST itself (so kernel can access PST via 0xd8000000)
            // Note: PST physical location determined during InitializeMMU
            PST[pstindex].IndexMode = PS_AZI;
            PST[pstindex].PhysicalPFN = 25;  // Fixed at page 25 (0x00032000)

            // Setup PST entry for PCB table (so kernel can access PCB via 0xe0000000)
            PST[psindex].IndexMode = PS_AZI;
            PST[psindex].PhysicalPFN = 32;  // Fixed at page 32 (0x00040000)

            // Configure Domain 0 (kernel) PCB
            ProcessControlBlock kernelPCB = PCBTable[0];

            // Calculate segment numbers from virtual addresses
            // TEXT at 0x08000000 = segment 1 (bit 27 set)
            // DATA at 0x00000000 = segment 0
            int textSegment = (int)((0x08000000 >> SGSHIFT) & 0x1F);  // Should be 1
            int dataSegment = (int)((0x00000000 >> SGSHIFT) & 0x1F);  // Should be 0

            // Program capability: Kernel text (segment 1)
            kernelPCB.ProgramCapabilities[textSegment] = (ushort)(PC_DIR | textindex);

            // Data capabilities:
            // DC_KDATA (0): Kernel data segment (read/write)
            kernelPCB.DataCapabilities[DC_KDATA] = (ushort)(dataindex | SG_RW);

            // DC_KTEXT (1): Kernel text segment - use DATA PSN for reading strings/data
            // Program fetches use textindex (code), but data reads need dataindex (data)
            kernelPCB.DataCapabilities[DC_KTEXT] = (ushort)(dataindex | SG_RW);

            // DC_PST (27): Access to PST (can modify MMU!)
            kernelPCB.DataCapabilities[DC_PST] = (ushort)(pstindex | SG_RW);

            // DC_PS (28): Access to PCB table (can modify domain capabilities!)
            kernelPCB.DataCapabilities[DC_PS] = (ushort)(psindex | SG_RW);

            // DC_KSTACK (29): Kernel stack (U-page)
            kernelPCB.DataCapabilities[DC_KSTACK] = (ushort)(stackindex | SG_RW);

            // Enable privileged instructions for kernel
            kernelPCB.PrivilegedInstructionsAllowed = true;

            // Initialize kernel domain state registers
            kernelPCB.TopOfStack = 0xE8000000;          // Start of U-page/stack segment
            kernelPCB.LowerLimit = 0;
            kernelPCB.HigherLimit = 0xFFFFFFFF;
            kernelPCB.TrapHandlerAddress = 0x08000100;  // Default trap handler

            // Set CPU registers
            regs.CAD = 0;  // Current domain = kernel
            regs.CED = 0;  // Executing domain = kernel
            regs.PC = 0x08000004;  // Kernel entry point (locore.c:start)
            regs.TOS = 0xE8000000; // Top of stack

            // Enable MMU
            EnableMMU();

            Logger.Log("ND-500: Kernel domain bootstrapped successfully", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Load kernel from a.out executable file
        ///
        /// Reads a.out header, extracts TEXT and DATA segments, allocates BSS,
        /// and bootstraps kernel domain.
        /// </summary>
        /// <param name="aoutFile">Path to a.out kernel file (e.g., "vmunix.out")</param>
        /// <param name="textBase">Virtual base address for kernel text (default: 0x08000000)</param>
        /// <exception cref="FileNotFoundException">If file not found</exception>
        /// <exception cref="InvalidDataException">If invalid a.out format</exception>
        public void LoadKernelAout(string aoutFile, uint textBase = 0x08000000)
        {
            Logger.Log($"ND-500: Loading kernel from a.out: {aoutFile}", Logger.LogLevel.Machine);

            // Read and validate a.out header
            var header = ReadAoutHeader(aoutFile);
            ValidateAoutHeader(header, aoutFile);

            // Auto-initialize MMU if needed
            if (PST == null)
            {
                InitializeMMU();
                InitializePhysicalMemory();
                InitializeDomainTracking();
            }

            // Switch to kernel domain for symbol registration
            SetSymbolDomain(0);

            // Extract and register symbols (before loading segments)
            if (header.SymbolSize > 0)
            {
                LoadedSymbol[] symbols = ExtractSymbolsFromAout(aoutFile, header);
                RegisterSymbolsWithCpu(symbols, textBase, 0x00000000);
            }

            // Load segments from a.out file
            var segments = LoadAoutSegments(aoutFile, header, isKernel: true, domain: 0);

            // Bootstrap kernel domain
            BootstrapKernelDomain(segments.TextPFN, segments.DataPFN, segments.StackPFN);

            // Set entry point from a.out header
            regs.PC = textBase + header.EntryPoint;

            Logger.Log($"ND-500: Kernel loaded from a.out, entry point: 0x{regs.PC:X8}", Logger.LogLevel.Machine);
        }

        // ═══════════════════════════════════════════════════════
        // USER DOMAIN (Domain 1-255) LOADING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load user program PSEG and DSEG files into specified domain
        ///
        /// This method loads a user application with complete isolation:
        ///
        /// 1. Validates domain number (must be 1-255, not kernel domain 0)
        /// 2. Loads PSEG and DSEG to physical memory
        /// 3. Allocates user stack
        /// 4. Sets up PST entries for user segments
        /// 5. Configures domain PCB with LIMITED capabilities:
        ///    - Access to own text/data/stack only
        ///    - NO access to kernel memory
        ///    - NO access to PST/PCB (cannot modify MMU)
        ///    - NO privileged instructions
        /// 6. User mode enabled (PAC flag set in capabilities)
        ///
        /// Multiple programs can be loaded into different domains - they are
        /// completely isolated by hardware. Domain 1 cannot access Domain 2's memory.
        /// </summary>
        /// <param name="psegFile">Path to user program PSEG file</param>
        /// <param name="dsegFile">Path to user program DSEG file</param>
        /// <param name="domain">Domain number (1-255)</param>
        /// <param name="textBase">Virtual base address for user text (default: 0xD0000000)</param>
        /// <param name="dataBase">Virtual base address for user data (default: 0xF0000000)</param>
        /// <exception cref="ArgumentException">If domain is 0 (kernel) or >= 256</exception>
        /// <exception cref="FileNotFoundException">If PSEG or DSEG file not found</exception>
        /// <exception cref="OutOfMemoryException">If insufficient physical memory</exception>
        public void LoadUserSegments(string psegFile, string dsegFile, byte domain,
                                     uint textBase = 0xD0000000, uint dataBase = 0xF0000000)
        {
            // Validate domain
            if (domain == 0)
                throw new ArgumentException("Domain 0 is reserved for kernel. Use LoadKernelSegments() instead.");

            if (domain >= MAXDOM)
                throw new ArgumentException($"Invalid domain number: {domain}. Must be 1-255.");

            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
            Logger.Log($"ND-500: Loading user program into domain {domain}", Logger.LogLevel.Machine);
            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");

            // Ensure MMU is initialized (kernel must be loaded first)
            if (PST == null)
            {
                throw new InvalidOperationException(
                    "MMU not initialized. Load kernel first with LoadKernelSegments() " +
                    "before loading user programs.");
            }

            // Mark domain as in use
            if (!domainsInUse[domain])
                domainsInUse[domain] = true;

            // Load segments to physical memory
            uint psegPFN = LoadPSEGToPhysical(psegFile);
            uint dsegPFN = LoadDSEGToPhysical(dsegFile);

            // Allocate user stack (16KB = 8 pages)
            uint stackPFN = AllocatePhysicalPages(8);

            // Setup user domain
            SetupUserDomain(domain, psegPFN, dsegPFN, stackPFN, textBase, dataBase);

            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
            Logger.Log($"ND-500: User program loaded into domain {domain}", Logger.LogLevel.Machine);
            // DEBUG: Debug.WriteLine($"  Text virtual: 0x{textBase:X8} → Physical PFN {psegPFN}");
            // DEBUG: Debug.WriteLine($"  Data virtual: 0x{dataBase:X8} → Physical PFN {dsegPFN}");
            // DEBUG: Debug.WriteLine($"  Stack virtual: 0xF8000000 → Physical PFN {stackPFN}");
            // DEBUG: Debug.WriteLine($"  Isolation: ACTIVE (cannot access kernel or other domains)");
            // DEBUG: Debug.WriteLine("═══════════════════════════════════════════════");
        }

        /// <summary>
        /// Setup user domain with loaded segments
        ///
        /// Configures PST and PCB for user program with restricted access.
        /// User program can only access its own memory, not kernel or other domains.
        /// </summary>
        private void SetupUserDomain(byte domain, uint psegPFN, uint dsegPFN, uint stackPFN,
                                     uint textBase, uint dataBase)
        {
            Logger.Log($"ND-500: Setting up user domain {domain}", Logger.LogLevel.Machine);

            // Allocate PST indices for this user program
            // Use domain-specific range to avoid conflicts
            int userTextPSN = 2000 + (domain * 10);    // 2010, 2020, 2030...
            int userDataPSN = 2000 + (domain * 10) + 1; // 2011, 2021, 2031...
            int userStackPSN = 2000 + (domain * 10) + 2; // 2012, 2022, 2032...

            // Setup PST entries for user segments (direct mapping)
            PST[userTextPSN].IndexMode = PS_AZI;
            PST[userTextPSN].PhysicalPFN = psegPFN;

            PST[userDataPSN].IndexMode = PS_AZI;
            PST[userDataPSN].PhysicalPFN = dsegPFN;

            PST[userStackPSN].IndexMode = PS_AZI;
            PST[userStackPSN].PhysicalPFN = stackPFN;

            // Configure user domain PCB
            ProcessControlBlock userPCB = PCBTable[domain];

            // Program capability: User text (segment 26 = 0xD0000000)
            // Extract segment number from virtual address
            int textSegment = (int)((textBase >> SGSHIFT) & 0x1F);  // 26
            int dataSegment = (int)((dataBase >> SGSHIFT) & 0x1F);  // 30
            int stackSegment = 31;  // 0xF8000000 = segment 31

            userPCB.ProgramCapabilities[textSegment] = (ushort)(PC_DIR | userTextPSN);

            // Data capabilities (with PAC flag for user mode access):
            // User data (read/write, user accessible)
            userPCB.DataCapabilities[dataSegment] = (ushort)(userDataPSN | SG_URW);

            // User text (read-only for data access, user accessible)
            userPCB.DataCapabilities[textSegment] = (ushort)(userTextPSN | SG_URO);

            // User stack (read/write, user accessible)
            userPCB.DataCapabilities[stackSegment] = (ushort)(userStackPSN | SG_URW);

            // NO access to kernel segments (leave as 0 = no capability)
            // This enforces isolation - user cannot access:
            // - DC_KDATA, DC_KTEXT (kernel memory)
            // - DC_PST, DC_PS (cannot modify MMU or domains)
            // - Other user domains (different PSN indices)

            // Disable privileged instructions
            userPCB.PrivilegedInstructionsAllowed = false;

            // Initialize domain state
            userPCB.TopOfStack = 0xF8000000;  // User stack segment
            userPCB.LowerLimit = textBase;
            userPCB.HigherLimit = 0xFFFFFFFF;

            Logger.Log($"ND-500: User domain {domain} setup complete (isolated, non-privileged)", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Load user program from a.out executable file
        /// </summary>
        /// <param name="aoutFile">Path to a.out user program file</param>
        /// <param name="domain">Domain number (1-255)</param>
        /// <param name="textBase">Virtual base address (default: 0xD0000000)</param>
        public void LoadUserAout(string aoutFile, byte domain, uint textBase = 0xD0000000)
        {
            if (domain == 0)
                throw new ArgumentException("Domain 0 is reserved for kernel");

            Logger.Log($"ND-500: Loading user program from a.out: {aoutFile} into domain {domain}", Logger.LogLevel.Machine);

            // Read a.out header
            var header = ReadAoutHeader(aoutFile);
            ValidateAoutHeader(header, aoutFile);

            // Mark domain as in use
            if (!domainsInUse[domain])
                domainsInUse[domain] = true;

            // Switch to user domain for symbol registration
            SetSymbolDomain(domain);

            // Extract and register symbols (before loading segments)
            if (header.SymbolSize > 0)
            {
                LoadedSymbol[] symbols = ExtractSymbolsFromAout(aoutFile, header);
                RegisterSymbolsWithCpu(symbols, textBase, 0xF0000000);
            }

            // Load segments from a.out
            var segments = LoadAoutSegments(aoutFile, header, isKernel: false, domain);

            // Setup user domain
            SetupUserDomain(domain, segments.TextPFN, segments.DataPFN, segments.StackPFN,
                            textBase, 0xF0000000);

            Logger.Log($"ND-500: User program loaded into domain {domain}", Logger.LogLevel.Machine);
        }

        // ═══════════════════════════════════════════════════════
        // A.OUT FILE FORMAT SUPPORT
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// a.out file header structure (ND-500 format, 32 bytes).
        /// All header, symbol-table and string-table fields are stored big-endian
        /// (pcc-nd500 src/include/nd500/a.out.h, aout_pack_exec / aout_pack_nlist).
        /// Same rules as nd500x src/ndlib/ndlib_aout.c.
        /// </summary>
        private struct AoutHeader
        {
            public uint Magic;          // Magic number (0x0109 for ND-500)
            public uint TextSize;       // Size of text segment in bytes
            public uint DataSize;       // Size of data segment in bytes
            public uint BssSize;        // Size of BSS segment in bytes
            public uint SymbolSize;     // Size of symbol table in bytes
            public uint EntryPoint;     // Entry point offset
            public uint TextRelocSize;  // Size of text relocations
            public uint DataRelocSize;  // Size of data relocations
        }

        private const uint OMAGIC = 0x0107;  // 0407
        private const uint NMAGIC = 0x0108;  // 0410
        private const uint IMAGIC = 0x0109;  // 0411 - what nd500-ld -i writes
        private const uint ZMAGIC = 0x010B;  // 0413 - what nd500-ld writes by default
        private const uint AOUT_HEADER_SIZE = 32;
        private const uint AOUT_ZMAGIC_TEXT_OFFSET = 2048;
        private const int AOUT_NLIST_SIZE = 12;

        /// <summary>Read a big-endian 32-bit value.</summary>
        private static uint ReadBE32(BinaryReader reader)
        {
            byte[] b = reader.ReadBytes(4);
            if (b.Length != 4) throw new EndOfStreamException();
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        /// <summary>Read a big-endian 16-bit value.</summary>
        private static ushort ReadBE16(BinaryReader reader)
        {
            byte[] b = reader.ReadBytes(2);
            if (b.Length != 2) throw new EndOfStreamException();
            return (ushort)((b[0] << 8) | b[1]);
        }

        /// <summary>
        /// File offset of the text segment (pcc-nd500 a.out.h N_TXTOFF): ZMAGIC puts text
        /// on the first 2048-byte page, the other magics right after the 32-byte header.
        /// Data, relocations, symbols and strings follow the text in that order.
        /// </summary>
        private static uint AoutTextOffset(AoutHeader header)
        {
            return header.Magic == ZMAGIC ? AOUT_ZMAGIC_TEXT_OFFSET : AOUT_HEADER_SIZE;
        }

        /// <summary>
        /// Loaded segment information
        /// </summary>
        private struct LoadedSegments
        {
            public uint TextPFN;   // Physical page frame number of text
            public uint DataPFN;   // Physical page frame number of data (includes BSS)
            public uint StackPFN;  // Physical page frame number of stack
            public uint TextSize;  // Size of text in bytes
            public uint DataSize;  // Size of data in bytes
            public uint BssSize;   // Size of BSS in bytes
        }

        /// <summary>
        /// Read a.out file header
        /// </summary>
        private AoutHeader ReadAoutHeader(string filename)
        {
            using (FileStream fs = File.OpenRead(filename))
            using (BinaryReader reader = new BinaryReader(fs))
            {
                AoutHeader header = new AoutHeader
                {
                    Magic = ReadBE32(reader),
                    TextSize = ReadBE32(reader),
                    DataSize = ReadBE32(reader),
                    BssSize = ReadBE32(reader),
                    SymbolSize = ReadBE32(reader),
                    EntryPoint = ReadBE32(reader),
                    TextRelocSize = ReadBE32(reader),
                    DataRelocSize = ReadBE32(reader)
                };

                return header;
            }
        }

        /// <summary>
        /// Validate a.out header
        /// </summary>
        private void ValidateAoutHeader(AoutHeader header, string filename)
        {
            // Check magic number (same set as nd500x ndlib_aout.c bad_magic)
            if (header.Magic != OMAGIC && header.Magic != NMAGIC &&
                header.Magic != IMAGIC && header.Magic != ZMAGIC)
            {
                throw new InvalidDataException(
                    $"Invalid a.out magic number in {filename}: 0x{header.Magic:X8}. " +
                    $"Expected 0x0107, 0x0108, 0x0109 or 0x010B (big-endian ND-500 a.out). " +
                    $"This may not be an ND-500 executable.");
            }

            // Check for relocations (object files not supported)
            if (header.TextRelocSize > 0 || header.DataRelocSize > 0)
            {
                throw new InvalidDataException(
                    $"a.out file {filename} contains relocations (object file). " +
                    $"Only fully linked executables are supported. " +
                    $"Link with 'ld' first to create executable.");
            }

            Logger.Log($"ND-500: Valid a.out header - Text: {header.TextSize}B, " +
                           $"Data: {header.DataSize}B, BSS: {header.BssSize}B, Entry: 0x{header.EntryPoint:X8}", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Load segments from a.out file
        /// </summary>
        private LoadedSegments LoadAoutSegments(string filename, AoutHeader header, bool isKernel, byte domain)
        {
            LoadedSegments result = new LoadedSegments();

            using (FileStream fs = File.OpenRead(filename))
            using (BinaryReader reader = new BinaryReader(fs))
            {
                // Text starts at N_TXTOFF: 2048 for ZMAGIC, after the 32-byte header otherwise
                fs.Seek(AoutTextOffset(header), SeekOrigin.Begin);

                // Load TEXT segment
                if (header.TextSize > 0)
                {
                    byte[] textData = reader.ReadBytes((int)header.TextSize);
                    int textPages = (int)((header.TextSize + NBPG - 1) / NBPG);

                    result.TextPFN = AllocatePhysicalPages(textPages);
                    result.TextSize = header.TextSize;

                    uint physAddr = PFNToPhysical(result.TextPFN);
                    for (int i = 0; i < textData.Length; i++)
                    {
                        SystemBus.WriteMemory(physAddr + (uint)i, textData[i]);
                    }

                    Logger.Log($"ND-500: Loaded TEXT from a.out ({header.TextSize} bytes)", Logger.LogLevel.Machine);
                }

                // Load DATA segment and allocate BSS
                uint totalDataSize = header.DataSize + header.BssSize;
                if (totalDataSize > 0)
                {
                    int dataPages = (int)((totalDataSize + NBPG - 1) / NBPG);
                    result.DataPFN = AllocatePhysicalPages(dataPages);
                    result.DataSize = header.DataSize;
                    result.BssSize = header.BssSize;

                    uint physAddr = PFNToPhysical(result.DataPFN);

                    // Load DATA
                    if (header.DataSize > 0)
                    {
                        byte[] dataData = reader.ReadBytes((int)header.DataSize);
                        for (int i = 0; i < dataData.Length; i++)
                        {
                            SystemBus.WriteMemory(physAddr + (uint)i, dataData[i]);
                        }
                        Logger.Log($"ND-500: Loaded DATA from a.out ({header.DataSize} bytes)", Logger.LogLevel.Machine);
                    }

                    // Zero BSS (uninitialized data)
                    if (header.BssSize > 0)
                    {
                        uint bssStart = physAddr + header.DataSize;
                        for (uint i = 0; i < header.BssSize; i++)
                        {
                            SystemBus.WriteMemory(bssStart + i, 0);
                        }
                        Logger.Log($"ND-500: Zeroed BSS ({header.BssSize} bytes)", Logger.LogLevel.Machine);
                    }
                }

                // Allocate stack
                int stackPages = isKernel ? 32 : 8;  // Kernel: 64KB, User: 16KB
                result.StackPFN = AllocatePhysicalPages(stackPages);
            }

            return result;
        }

        // ═══════════════════════════════════════════════════════
        // SYMBOL EXTRACTION AND REGISTRATION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Loaded symbol from a.out file (simplified structure for internal use)
        /// </summary>
        private struct LoadedSymbol
        {
            public string Name;        // Symbol name
            public uint Address;       // Offset within segment
            public byte Type;          // N_TEXT, N_DATA, N_BSS, etc.
            public bool IsExternal;    // External symbol flag
            public bool IsUndefined;   // Undefined (unresolved) symbol
        }

        /// <summary>
        /// Symbol type constants from a.out nlist structure
        /// </summary>
        private const byte N_UNDF = 0x00;  // Undefined
        private const byte N_ABS = 0x02;   // Absolute
        private const byte N_TEXT = 0x04;  // Text segment
        private const byte N_DATA = 0x06;  // Data segment
        private const byte N_BSS = 0x08;   // BSS segment
        private const byte N_EXT = 0x01;   // External symbol
        private const byte N_TYPE = 0x1E;  // Type mask

        /// <summary>
        /// Extract symbols from a.out file
        /// Reads symbol table and string table from a.out format
        /// </summary>
        /// <param name="filename">Path to a.out file</param>
        /// <param name="header">Parsed a.out header</param>
        /// <returns>Array of loaded symbols</returns>
        private LoadedSymbol[] ExtractSymbolsFromAout(string filename, AoutHeader header)
        {
            if (header.SymbolSize == 0)
            {
                Logger.Log("ND-500: No symbols in a.out file", Logger.LogLevel.Machine);
                return new LoadedSymbol[0];
            }

            using (FileStream fs = File.OpenRead(filename))
            using (BinaryReader reader = new BinaryReader(fs))
            {
                // Calculate file offsets (a.out.h N_SYMOFF / N_STROFF)
                uint symbolTableOffset = AoutTextOffset(header) + header.TextSize + header.DataSize +
                                         header.TextRelocSize + header.DataRelocSize;
                uint stringTableOffset = symbolTableOffset + header.SymbolSize;

                // Read symbol table entries (12 bytes each on disk, big-endian)
                int symbolCount = (int)(header.SymbolSize / AOUT_NLIST_SIZE);
                LoadedSymbol[] symbols = new LoadedSymbol[symbolCount];

                fs.Seek(symbolTableOffset, SeekOrigin.Begin);

                // Temporary storage for raw symbol entries
                uint[] n_strx = new uint[symbolCount];
                byte[] n_type = new byte[symbolCount];
                uint[] n_value = new uint[symbolCount];

                // Read all symbol entries
                for (int i = 0; i < symbolCount; i++)
                {
                    n_strx[i] = ReadBE32(reader);       // String table offset
                    n_type[i] = reader.ReadByte();      // Type and binding
                    reader.ReadByte();                   // n_other (unused)
                    ReadBE16(reader);                    // n_desc
                    n_value[i] = ReadBE32(reader);      // Value/address
                }

                // Read string table
                fs.Seek(stringTableOffset, SeekOrigin.Begin);
                uint stringTableSize = ReadBE32(reader);
                byte[] stringData = new byte[stringTableSize];
                fs.Seek(stringTableOffset, SeekOrigin.Begin);
                reader.Read(stringData, 0, (int)stringTableSize);

                // Convert to LoadedSymbol array
                for (int i = 0; i < symbolCount; i++)
                {
                    // Extract symbol name from string table
                    string symbolName;
                    if (n_strx[i] == 0 || n_strx[i] >= stringTableSize)
                    {
                        symbolName = "(invalid)";
                    }
                    else
                    {
                        // Find null terminator
                        int startIdx = (int)n_strx[i];
                        int endIdx = startIdx;
                        while (endIdx < stringData.Length && stringData[endIdx] != 0)
                            endIdx++;
                        symbolName = System.Text.Encoding.ASCII.GetString(stringData, startIdx, endIdx - startIdx);
                    }

                    // Parse symbol type
                    byte baseType = (byte)(n_type[i] & N_TYPE);
                    bool isExternal = (n_type[i] & N_EXT) != 0;
                    bool isUndefined = (baseType == N_UNDF);

                    symbols[i] = new LoadedSymbol
                    {
                        Name = symbolName,
                        Address = n_value[i],
                        Type = baseType,
                        IsExternal = isExternal,
                        IsUndefined = isUndefined
                    };
                }

                Logger.Log($"ND-500: Extracted {symbolCount} symbols from a.out", Logger.LogLevel.Machine);
                return symbols;
            }
        }

        /// <summary>
        /// Register extracted symbols with CPU for debugging and disassembly
        /// Maps symbol addresses to virtual addresses and registers them with CpuBase
        /// </summary>
        /// <param name="symbols">Array of extracted symbols</param>
        /// <param name="textBase">Virtual base address for text segment</param>
        /// <param name="dataBase">Virtual base address for data segment</param>
        private void RegisterSymbolsWithCpu(LoadedSymbol[] symbols, uint textBase, uint dataBase)
        {
            if (symbols.Length == 0)
                return;

            int registeredCount = 0;

            for (int i = 0; i < symbols.Length; i++)
            {
                var sym = symbols[i];

                // Skip undefined symbols
                if (sym.IsUndefined)
                    continue;

                // Calculate absolute virtual address
                uint virtualAddress = sym.Address;
                SymbolType symbolType = SymbolType.Unknown;

                if (sym.Type == N_TEXT)
                {
                    virtualAddress += textBase;
                    symbolType = SymbolType.Text | SymbolType.Code;
                }
                else if (sym.Type == N_DATA)
                {
                    virtualAddress += dataBase;
                    symbolType = SymbolType.Data;
                }
                else if (sym.Type == N_BSS)
                {
                    // BSS follows DATA
                    virtualAddress += dataBase;
                    symbolType = SymbolType.Bss;
                }
                else if (sym.Type == N_ABS)
                {
                    // Absolute symbols use their address as-is
                    symbolType = SymbolType.Absolute;
                }
                else
                {
                    // Skip unknown symbol types
                    continue;
                }

                // Mark as external if needed
                if (sym.IsExternal)
                    symbolType |= SymbolType.External;

                // Register with CPU
                AddSymbol(virtualAddress, sym.Name, symbolType);
                registeredCount++;
            }

            Logger.Log($"ND-500: Registered {registeredCount} symbols with CPU", Logger.LogLevel.Machine);
        }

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
                SystemBus.WriteMemory(physicalAddr + (uint)i, programData[i]);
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
                WritePhysical8(physByteBase + (uint)i, data[i], Emulated.HW.Common.Memory.MachineMemory.MemoryAccessType.Write);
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
                SystemBus.WriteMemory(physicalAddr + i, 0);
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
                    SystemBus.WriteMemory(pteAddr, (byte)(pte >> 24));
                    SystemBus.WriteMemory(pteAddr + 1, (byte)(pte >> 16));
                    SystemBus.WriteMemory(pteAddr + 2, (byte)(pte >> 8));
                    SystemBus.WriteMemory(pteAddr + 3, (byte)(pte & 0xFF));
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
                SystemBus.WriteMemory(physAddr + (uint)i, data[i]);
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
                        SystemBus.WriteMemory32(pageTableAddr + (page * 4), pte);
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
                        SystemBus.WriteMemory32(l1TableAddr + (l1Idx * 4), l1Entry);

                        // Fill L2 table entries
                        uint pagesInThisL2 = Math.Min(L2_ENTRIES, totalPages - pageIndex);
                        for (uint l2Idx = 0; l2Idx < pagesInThisL2; l2Idx++)
                        {
                            uint pte = (basePFN + pageIndex) | PTE_READONLY;  // page number + read-only bit
                            SystemBus.WriteMemory32(l2TableAddr + (l2Idx * 4), pte);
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
                            SystemBus.WriteMemory32(dataPageTableAddr + (page * 4), pte);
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

        // ═══════════════════════════════════════════════════════
        // MEMORY STATISTICS AND QUERYING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Physical memory statistics
        /// </summary>
        public class PhysicalMemoryStats
        {
            public uint TotalPages { get; set; }
            public uint AllocatedPages { get; set; }
            public uint FreePages { get; set; }
            public float UtilizationPercent { get; set; }
            public uint TotalBytes { get; set; }
            public uint AllocatedBytes { get; set; }
            public uint FreeBytes { get; set; }
        }

        /// <summary>
        /// Represents an allocated physical memory region
        /// </summary>
        public class AllocatedRegion
        {
            public uint BasePFN { get; set; }
            public uint PageCount { get; set; }
            public byte DomainNumber { get; set; }
            public int SegmentNumber { get; set; }
            public string SegmentType { get; set; }
            public bool IsPageTable { get; set; }
            public int PSTIndex { get; set; }
        }

        /// <summary>
        /// Get physical memory statistics
        /// </summary>
        public PhysicalMemoryStats GetPhysicalMemoryStats()
        {
            uint totalPages = totalPhysicalMemorySize / (uint)NBPG;
            uint freePages = (uint)freePageFrames.Count;
            uint allocatedPages = totalPages - freePages;

            return new PhysicalMemoryStats
            {
                TotalPages = totalPages,
                AllocatedPages = allocatedPages,
                FreePages = freePages,
                UtilizationPercent = totalPages > 0 ? (float)allocatedPages / totalPages * 100.0f : 0.0f,
                TotalBytes = totalPhysicalMemorySize,
                AllocatedBytes = allocatedPages * (uint)NBPG,
                FreeBytes = freePages * (uint)NBPG
            };
        }

        /// <summary>
        /// Get total memory usage for a domain (in pages)
        /// </summary>
        public uint GetDomainMemoryUsage(byte domainNum)
        {
            if (domainNum >= MAXDOM || loadedDomains[domainNum] == null || !loadedDomains[domainNum].IsLoaded)
                return 0;

            uint totalPages = 0;
            for (int i = 0; i < loadedDomains[domainNum].Segments.Count; i++)
            {
                var seg = loadedDomains[domainNum].Segments[i];
                totalPages += seg.PageCount;

                // Count page table if using ASI mode (multi-page segment)
                if (seg.PageCount > 1)
                {
                    totalPages += 1;  // Page table itself takes 1 page
                }
            }
            return totalPages;
        }

        /// <summary>
        /// Get all allocated memory regions sorted by PFN
        /// </summary>
        public List<AllocatedRegion> GetAllAllocatedRegions()
        {
            var regions = new List<AllocatedRegion>();

            for (int domain = 0; domain < MAXDOM; domain++)
            {
                if (loadedDomains[domain] == null || !loadedDomains[domain].IsLoaded)
                    continue;

                for (int s = 0; s < loadedDomains[domain].Segments.Count; s++)
                {
                    var seg = loadedDomains[domain].Segments[s];
                    regions.Add(new AllocatedRegion
                    {
                        BasePFN = seg.BasePFN,
                        PageCount = seg.PageCount,
                        DomainNumber = (byte)domain,
                        SegmentNumber = seg.SegmentNumber,
                        SegmentType = seg.Type.ToString(),
                        IsPageTable = false,
                        PSTIndex = seg.PSTIndex
                    });

                    // Add page table entry if using ASI mode (multi-page segment)
                    if (seg.PageCount > 1)
                    {
                        var pstEntry = PST[seg.PSTIndex];
                        if (pstEntry.IndexMode == PS_ASI)
                        {
                            regions.Add(new AllocatedRegion
                            {
                                BasePFN = pstEntry.PhysicalPFN,
                                PageCount = 1,
                                DomainNumber = (byte)domain,
                                SegmentNumber = seg.SegmentNumber,
                                SegmentType = "PageTable",
                                IsPageTable = true,
                                PSTIndex = seg.PSTIndex
                            });
                        }
                    }
                }
            }

            // Sort by BasePFN for ordered display
            regions.Sort((a, b) => a.BasePFN.CompareTo(b.BasePFN));

            return regions;
        }

        // ═══════════════════════════════════════════════════════
        // UNIFIED HIGH-LEVEL API
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Load program from any supported format (auto-detect)
        ///
        /// This is a convenience method that auto-detects file format and loads accordingly:
        /// - .pseg files: Expects companion .dseg file
        /// - .out files: a.out executable format
        /// - Auto-determines if kernel or user based on isKernel parameter
        /// </summary>
        /// <param name="filename">Path to program file (.pseg or .out)</param>
        /// <param name="isKernel">True to load as kernel (Domain 0), false for user program</param>
        /// <param name="domain">Domain number for user programs (ignored if isKernel=true)</param>
        public void LoadProgram(string filename, bool isKernel = false, byte domain = 0)
        {
            if (!File.Exists(filename))
                throw new FileNotFoundException($"Program file not found: {filename}");

            // Detect format by extension
            string ext = Path.GetExtension(filename).ToLowerInvariant();

            if (ext == ".pseg")
            {
                // Expect companion .dseg file
                string dsegFile = Path.ChangeExtension(filename, ".dseg");
                if (!File.Exists(dsegFile))
                    throw new FileNotFoundException($"Companion DSEG file not found: {dsegFile}");

                if (isKernel)
                    LoadKernelSegments(filename, dsegFile);
                else
                    LoadUserSegments(filename, dsegFile, domain);
            }
            else if (ext == ".out")
            {
                // a.out executable
                if (isKernel)
                    LoadKernelAout(filename);
                else
                    LoadUserAout(filename, domain);
            }
            else
            {
                throw new InvalidDataException(
                    $"Unsupported file format: {ext}. " +
                    $"Supported formats: .pseg (with .dseg), .out (a.out executable)");
            }
        }
    }
}
