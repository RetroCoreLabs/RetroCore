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
    // Which pages of the memory are free, and how much each domain uses.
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
                    Bus.WriteMemory32(a, 0);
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
    }
}
