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
    // Which domains and which entries in the physical segment table are in use.
    public partial class CpuND500
    {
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
    }
}
