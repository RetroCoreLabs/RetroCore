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
    // Loads kernel and user programs from segment files and a.out files.
    public partial class CpuND500
    {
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
                Bus.WriteMemory(physicalAddr + (uint)i, psegData[i]);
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
                Bus.WriteMemory(physicalAddr + (uint)i, dsegData[i]);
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
                        Bus.WriteMemory(physAddr + (uint)i, textData[i]);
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
                            Bus.WriteMemory(physAddr + (uint)i, dataData[i]);
                        }
                        Logger.Log($"ND-500: Loaded DATA from a.out ({header.DataSize} bytes)", Logger.LogLevel.Machine);
                    }

                    // Zero BSS (uninitialized data)
                    if (header.BssSize > 0)
                    {
                        uint bssStart = physAddr + header.DataSize;
                        for (uint i = 0; i < header.BssSize; i++)
                        {
                            Bus.WriteMemory(bssStart + i, 0);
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
    }
}
