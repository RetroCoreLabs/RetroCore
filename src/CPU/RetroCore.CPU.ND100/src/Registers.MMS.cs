//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.CPU.ND100
{

    // =============================
    // THE MEMORY MANAGEMENT SYSTEM
    // =============================

    /* ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr.pdf:
	 
		The hardware memory management module is necessary for running the SINTRAN III/VS(Virtual Storage) operating system.
		The SINTRAN III/VS operating system includes:
			— 64 K words (128 K bytes) virtual address range for each user independent of physical memory capacity.
			— Dynamic allocation/relocation of programs in memory.
			— Memory protection.

		The implementation of the memory management system is based on two major subsystems:
			— The Paging System.
			— The Memory Protection System.

		The paging system maps a 16 bit virtual address (describing a user’s 64 K word virtual storage) into a 19 bit physical address,
		thus extending the physical address space to 512 K words.The paging system also has an extended mode which handles physical memory space up to 16 M words (32 M bytes).
		This mode gives a 24 bit physical address.

		The implementation of paging is based on dividing physical memory into 1 K word pages which, under operating system control, are assigned to active programs.
		Four page tables of 64 words each hold the physical page numbers assigned to an active program.
		These tables are located in high speed registers, reducing paging overhead to practically zero.

		The memory protection system may be divided into two subsystems:
			— The Page Protect System.
			— The Ring Protect System.

		The page protect system allows a page to be protected from read, write or instruction fetch accesses or any combination of these.

		The ring protect system places each page and each user on one of four priority rings.
		A page on one specific ring may not be accessed by a program that is assigned a lower priority ring number.
		This system is used to protect system programs from user programs, the operating system from its subprograms and the system kernel from the rest of the operating system.


		Memory Management consists of:
		— 4 page tables (ND100) or 16 page tables (ND110)
		— 16 paging control registers.
		— A paging status register.
		— A page protection system.
		— A ring protection system.
	    - A Memory Map Table
	    - A Segment Map table

		The page size is fixed to 1K words, thus each page table will map the full 64K virtual address space of the ND-100.

		ND-100 has 4 page tables. Which one to be used is selected by the Paging Control Register (PCR) on the current program level.
		In PCR the information is either taken from the PT field or the APT field. One is to be selected.
		The aiternative page table is used if the memory reference is not P relative and status bit 0 (PTM) is 1.


		Read chapter "2.3.3 The Paging System"++ in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		Read chapter 3 "Memory Management System" in "ND-06026-1-EN ND-110 Functional Description.pdf"
	*/


    /// <summary>
    /// Part of Registers - contains registers for MMS part
    /// </summary>
    public partial class Registers : RegistersBase
    {


        public PagingTables pagingTables;

        #region Error Correction Control
        /*
		Chapter 2.4.4.1, page 2-52 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr

		The error correction control register is loaded by executing the instruction:

		TRR ECCR

		*/

        /// <summary>
        /// ECCR register bit flags
        /// </summary>
        [System.Flags]
        public enum ECCRFlags : ushort
        {
            None = 0,
            /// <summary>
            /// Bit 0: 0TS - Simulate memory error in bit 0
            /// </summary>
            SimulateErrorBit0 = 1 << 0,
            /// <summary>
            /// Bit 1: 15T - Simulate memory error in bit 15
            /// </summary>
            SimulateErrorBit15 = 1 << 1,
            /// <summary>
            /// Bit 2: ANY - Enable parity interrupt on all errors (reset for only multiple-bit errors)
            /// </summary>
            EnableParityInterruptOnAllErrrors = 1 << 2,
            /// <summary>
            /// Bit 3: DIS - Disable ECC System and parity interrupt
            /// </summary>
            DisableECC = 1 << 3,
            /// <summary>
            /// Bit 4: 6TS - Simulate memory error in bit 6
            /// </summary>
            SimulateErrorBit6 = 1 << 4,

            /// <summary>
            /// Mask to check all Simulate Error bits
            /// </summary>
            SimulateErrorMask = SimulateErrorBit0 | SimulateErrorBit15 | SimulateErrorBit6
        }

        /// <summary>
        /// ECCR - Error Correction Control Register 
        /// This register controls the error correction network.
        ///
        /// ECCR is loaded by the TRR instruction.
        /// However, since ECCR is accessed via ND-100 bus, the microprogram perfroms the equivalent og en IOXT to address 100115
        ///
        /// Page 128, ND-06.026.1 EN
        /// </summary>
        public ECCRFlags ECCR { get; set; }


        /// <summary>
        /// Helper register to detect simulated ECCR bits. Is set by SetECCR bits when we have a physical write to memory.
        /// Its bits are checked on physical READ - and if set then we have a parity error.
        /// (Should be an array for all physical memory locations to be 100% correct but i think this is enough to dected LOCAL memory which is the main purpose)
        /// </summary>
        public ushort ECBits { get; set; }

        /// <summary>
        /// Per-physical-word simulated bad-ECC latch (address -> simulated error bits).
        /// </summary>
        /// <remarks>
        /// This MUST be per-address, not the single <see cref="ECBits"/> global. TPE MEM's
        /// PARITY ERROR DETECTION test writes a bad-ECC word, then executes several
        /// instructions - each an instruction FETCH, i.e. a local READ - before reading the
        /// word back. A single global latch is consumed by the first of those fetches, firing
        /// the level-14 parity interrupt at the wrong address and clearing the latch, so the
        /// intended read sees nothing ("Did not get parity error interrupt"). Keyed by physical
        /// word address, only a read of the SAME word fires.
        /// </remarks>
        public readonly System.Collections.Generic.Dictionary<uint, ushort> ECLatch = new System.Collections.Generic.Dictionary<uint, ushort>();



        internal void SetECCR(ushort val)
        {
            ECCRFlags newECCR = (ECCRFlags)val;
            if (ECCR != newECCR)
            {
                ECCR = newECCR;

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                {
                    string opts = "";

                    if ((ECCR & ECCRFlags.SimulateErrorBit0) != 0)
                    {
                        opts += "[0TS | Simulate memory error in bit 0] ";
                    }

                    if ((ECCR & ECCRFlags.SimulateErrorBit15) != 0)
                    {
                        opts += "[15T | Simulate memory error in bit 15] ";
                    }

                    if ((ECCR & ECCRFlags.EnableParityInterruptOnAllErrrors) != 0)
                    {
                        opts += "[ANY | Enable parity interrup on all errors] ";
                    }

                    if ((ECCR & ECCRFlags.DisableECC) != 0)
                    {
                        opts += "[DIS | Disable ECC System and parity interrupt] ";
                    }

                    if ((ECCR & ECCRFlags.SimulateErrorBit6) != 0)
                    {
                        opts += "[6TS | Simualate memory error in bit 6] ";
                        Logger.Log($"ECCR = {Numeric.Num2Str((ushort)ECCR)} {opts}", Logger.LogLevel.CPU);
                    }
                }
            }
        }

        /// <summary>
        /// Cache Clear (TRR 10 / TRR CCL).
        /// Clears the cache. ECCR detection happens during memory access in ReadPhysicalMemory/WritePhysicalMemory.
        /// </summary>
        internal void CacheClear()
        {
            // Cache clear - no ECCR detection here, that happens during memory access
        }

        #endregion Error Correction Control

        #region Feedback information from the memory system
        /*
		Chapter 2.4.4.2, page 2-53 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr 

		Feedback information from the memory system is given in two status registers:
			- PEA (Parity Error Address).  
			- PES (Parity Error Status).
		Both registers are read to the A register by the TRA instruction.

		TRA PEA
		TRA PES

		Not really used in the Emulator as we will not have E
		*/


        /// <summary>
        /// PEA - Parity Error Address
        /// A PEA register holds the 16 least significant address bits of the last memory reference.
        /// (LBD15-LBD0)
        ///
        /// Note: In a real ND machine the PEA register (together with the PES register can be "locked" for update, and only a TRR can unlock them)
        /// </summary>
        public ushort PEA { get; internal set; }
        internal bool PEA_Locked { get; set; }


        /// <summary>
        /// SET PEA (Parity Error Address) and LOCK it
        /// A PEA register holds the 16 least significant address bits of the last memory reference.
        /// </summary>
        /// <param name="value"></param>
        public void SetPEA(ushort value)
        {
            if (PEA_Locked) return;
            PEA = value;
            PEA_Locked = true;
        }

        public void ClearPEA()
        {
            PEA = 0;
            PEA_Locked = false;
        }

        public void UnlockPEA()
        {
            PEA_Locked = false;
        }


        /// <summary>
        /// PES - Parity Error Status
        /// Contains most significant 8 bits of last memory reference, and status bits
        /// </summary>
        /// 
        /// +-----+---+-----+------------+--------------------------------------------+
        /// |  15 | 14| 13  | 12  -    8 |     7                 -               0    |
        /// +-----+---+-----+---------------------------------------------------------+
        /// |FETCH|DMA|FATAL| Error code | Upper 8 bits of physical addr (LBD23-LBD16 |
        /// +-----+---+-----+------------+--------------------------------------------+
        ///
        /// Bits 0-7: Most significant address bits of the last memory reference.
        /// Bits 8-12: Error code field which points out the failing and corrected bit if a single bit error has occurred(see bit 13).
        ///		Analyzing ND-120 schematics, the hardware signals are:
        ///		 8  - LOERR (low error signal)
        ///		 9  - HIERR (high error signal)
        ///	     10 - CORR_n (correction signal from SIP1M RAM chips)
        ///	     11 - Pulled high (always 1)
        ///	     12 - Pulled high (always 1)
        ///		
        ///		The error code values are hardware-specific codes from ECC logic:
        ///		- Bit 0 error: 3 (octal) = 0x03 → bits 8-9 set
        ///		- Bit 15 error: 34 (octal) = 0x1C → bits 8-12 set (all 5 bits)
        ///		- Bit 6 error: 15 (octal) = 0x0D → bits 8, 10, 11 set
        ///		
        ///		Bits 11-12 are always set to 1 (pulled high) regardless of error type.
        ///		Refer to table 11 and 12 in "ND-06026-1-EN ND-110 Functional Description.pdf"
        /// Bit 13: FATAL - If fatal is set 1, a multiple error has occurred and the error code does not contain relevant information.
        ///                 Fatal not set ('0') means single bit error (bit number found in error code) or good data(error code = 0).
        ///		         	(In the ND-120 cpu, the FATAL bit is pulled high always)
        ///			
        /// Bit 14: DMA   - Error occurred during DMA reference. (connected to the CGNT50_n signal in ND-120)
        /// Bit 15: FETCH — Error occurred during instruction fetch or during an examine (EXAM) or a deposit(DEP) instruction.
        ///
        /// When the error condition occurs, the content of PES and PEA is locked and not released until TRA PEA is executed.
        /// These registers do not contain correct information unless an internal interrupt with code 10 or 11 (parity error and memory out of range) is detected.
        ///
        /// 
        /// Note: In a real ND machine the PES register (together with the PEA register can be "locked" for update, and only a TRR can unlock them). See PAL 45009/UERROR IN ND-120 for details.
        public ushort PES { get; internal set; }
        internal bool PES_Locked { get; set; }

        public void SetPES(ushort value)
        {
            if (PES_Locked) return;
            PES = value;
            PES_Locked = true;
        }


        public void ClearPES()
        {
            PES = 0;
            PES_Locked = false;
        }

        public void UnlockPES()
        {
            PES_Locked = false;
        }

        #endregion Feedback information from the memory system

        // <summary>
        // Ring Protetcion System (R0-R3)
        // </summary>
        // 
        // Ring 0 - User Programs
        // Ring 1 - Compilers, assembiers, data base systems
        // Ring 2 - Operating system, File system, I/O system
        // Ring 3 - Kernel of operating system
        //public byte Ring { get; set; }

        /// <summary>
        /// PCR - Paging Control Register
        /// There is one PCR (paging control register) for each level.
        /// The setting of the PCRs is done by the operating system prior to the program execution.
        /// Only one PCR may be written into at a time by the instruction TRR PCR.
        /// </summary>
        ///
        /// MMS-1 and MMS2
        /// ==============
        /// 
        /// +-----------+------+-------+---------+---+-------+
        /// |15   -   11| 10-9 | 8 - 7 | 6  -  3 | 2 | 1 - 0 | 
        /// +-----------+------+-------+---------+---+-------+
        /// | Not avail |  PT  | APT   | Level   | 0 | Ring  |
        /// +-----------+------+-------+---------+---+-------+
        /// 
        /// Bits 11-15:		Not assigned
        /// Bits 9-10:		Page table number {0-3)
        /// Bits 7-8:		Alternative page table number(0-3)
        /// Bits 3-6:		Program level(PCR number) (0-15)
        /// Bit 2:			Equals zero
        /// Bits 0-1:		Ring number(0-3)
        ///
        ///
        /// MMS-2
        /// =====
        /// 
        ///	MMS-2 Supports an extended PCR that supports 16 page tables, and hence needs 4 bits pr page table
        /// 
        /// +-----------+------+-------+---------+---+-------+
        /// |15         | 14-11|10 - 7 | 6  -  3 | 2 | 1 - 0 | 
        /// +-----------+------+-------+---------+---+-------+
        /// | Not avail |  PT  | APT   | Level   | 1 | Ring  |
        /// +-----------+------+-------+---------+---+-------+
        /// 
        /// Bit 15:			Not assigned
        /// Bits 11-14:		Page table number, 4 bits  (0-15)
        /// Bits 7-10:		Alternative page table number, 4 bits. (0-15)
        /// (Corrected 2026-12-12: these lines said "13-15 not assigned" and "10-12" for the page table,
        /// which disagreed with the drawing above. The drawing is right: SINTRAN's PCCS table in the carved
        /// K05/L07/M06 images decodes with PT in bits 14-11, e.g. L07 level 11 = 065736 octal = PT 15, APT 7.)
        /// Bits 3-6:		Program level(PCR number), 4 bits. (0-15)
        /// Bit 2:			Must be 1 to identify that this is the version supporting up to 16 page tables
        /// Bits 0-1:		Ring number(0-3)
        ///
        ///
        ///
        /// Transferring the A-reg. to the PCR:
        /// -----------------------------------
        /// 
        /// The instruction TRR PCR transfers the A-reg.to the PCR.After executing this instruction, PCR has the following format:
        ///		PT - set
        ///		APT - set
        ///		Level = 0
        ///		Ring = set
        ///
        /// Transferring the PCR to the A-reg:
        /// ----------------------------------
        ///
        /// For maintenace purposes it may be desirable to read back the content of the 16
        /// PCRs to the A-register.This is done by executing the TRA PCR instruction.
        /// 
        /// After executing this instruction, the A-register has the following format:
        ///		NA - zero
        ///		PT - set
        ///		APT - set
        ///		Level - zero
        /// Ring - set
        public ushort[] PCR;

        /// <summary>
        /// Ring on the current level
        /// </summary>
        public byte PCR_ring
        {
            get
            {
                ushort pcr = PCR[PIL];      // Read out the Page Control Register for the current level
                return (byte)(pcr & 0x03);       // 2 lower bits of the PCR is the Ring the current level is using				
            }
        }



        /// <summary>
        /// PGS - Paging status Register
        /// (Also known as PSR - Paging Status Register)
        /// </summary>
        ///
        /// The first generation of Memory management had 4 pages (2 bit) (MMS-1)
        /// +---+---+-----------+-------+---------------+
        /// |15 |14 | 13  -   8 | 7 - 6 | 5     -     0 |
        /// +---+---+-----------+-------+---------------+
        /// |FF |PM | Not avail |  PT   |    VPN        |
        /// +---+---+-----------+-------+---------------+
        ///
        /// The second generation of Memory management had 16 pages (2 bit) (MMS-2)
        /// +---+---+--------+----------+---------------+
        /// |15 |14 | 13  -  |9  -- - 6 | 5     -     0 |
        /// +---+---+--------+----------+---------------+
        /// |FF |PM |N.avail |   PT     |    VPN        |
        /// +---+---+--------+----------+---------------+
        ///
        ///
        ///
        /// 
        /// FF = Fetch Fault. Memory management interrupt occurred during an instruction fetch.
        /// 
        /// PM = Permit Violation.
        ///		1 = permit violation interrupt (read, write, fetch protect system).
        ///		0 = ring protection violation interrupt.
        ///	Permit violation has priority if both conditions occur.
        ///
        /// If bit 15 is a one, the page fault or protection violation occurred during the fetch of an instruction.In this case,
        /// the P register has not been incremented and the instruction causing the violation {and the restart point) is found from the P register on the program level which caused the interrupt.
        /// 
        /// If bit 15 is zero, the page fault or protection violation occurred during the data cycies of an instruction.
        /// In this case, the P register points to the instruction after the instruction causing the internal hardware status interrupt.
        /// When the cause of the internal hardware status interrupt has been removed, the restart point will be found by subtracting one from the P register.
        /// 
        public int PGS { get; set; }

        /// <summary>
        /// Decides if the PGS register is locked for updates
        /// Errors locks the PGS register, reading the register with TRA PGS Unlocks it again
        /// </summary>
        public bool PGS_Locked { get; set; }

        public void SetPGS(ushort value)
        {
            if (PGS_Locked) return;

            PGS = value;
            if (value != 0)
            {
                PGS_Locked = true;
            }

        }


        #region Properties used by ND-110 Segment instructions

        /// <summary>
        /// Bank number of segment table
        /// Updated by WGLOB()
        /// </summary>
        public ushort STBNK { get; internal set; }

        /// <summary>
        /// Start address witin bank (STSRT) (Must be divisable by 8)
        /// Updated by WGLOB()
        /// </summary>
        public ushort STSRT { get; internal set; }

        /// <summary>
        /// Bank number of core map table (CMBUK)
        /// Updated by WGLOB()
        /// </summary>
        public ushort CMBUK { get; internal set; }
        #endregion Properties used by ND-110 Segment instructions

        void ResetRegsMMS()
        {

            IIE = 0;
            IID = 0;

            PID = 0;
            PIE = 0;

            ACTL = 1;

            // Creating ShadowMemory for PagingTables						
            pagingTables = new PagingTables(mmsType);


            PGS = 0;

            PCR = new ushort[16];
            for (int i = 0; i < 16; i++)
            {
                PCR[i] = 0;
            }

        }

        /// <summary>
        /// Returns the 8 high bits of the Status Register Indicators. The low 8 bits live in STS class
        /// </summary>
        /// <returns></returns>
        public ushort ReadHiBits()
        {
            // Return the 8 high bits os the Status Register

            int stsHi = 0;

            if (IONI) stsHi |= 1 << 15;
            if (PONI) stsHi |= 1 << 14;
            if (SEXI) stsHi |= 1 << 13;
            if (N100) stsHi |= 1 << 12;

            stsHi |= ((PIL & 0xF) << 8);

            return (ushort)stsHi;

        }
    }



    /// <summary>
    /// Paging Tables for shadow memory
    /// </summary>
    public class PagingTables
    {
        /// <summary>
        /// What kind of MMS is this
        /// </summary>
        internal MMSType mmsType;


        /// <summary>
        /// The Shadow RAM "chip"
        /// </summary>
        internal ushort[] shadowRam;

        /// <summary>
        /// Start address of Shadow RAM
        /// </summary>
        internal uint shadowRamAddress;

        /// <summary>
        /// Start address of "Normal mode" 4 page tables
        /// </summary>
        uint shadowRamNormalMode4pt = 0xFF00; // 177400


        /// <summary>
        /// Start address of "Extended mode" 4 page tables
        /// </summary>
        uint shadowRamExtenedMode4pt = 0xFE00;  //177.000

        /// <summary>
        ///Start address of "Extended mode" 16 page tables (for MMS2 only)
        /// </summary>
        uint shadowRamExtenedMode16pt = 0xF800; // 177.400


        /// <summary>
        /// Bit 27 - Page used (bit 11 of the first word of the page table entry)
        /// (Corrected 2026-12-12: said "Bit 26"; the constant below has always been bit 27.)
        ///
        /// If PGU = 1, the page has been used. The bit is automatically set whenever the page is accessed and it remains set.
        /// The bit is cleared by program.
        /// This bit may be used in operating systems to determine which page should be swapped.
        /// </summary>
        const uint PGU_FLAG = 1 << 27;

        /// <summary>
        /// Bit 28 - Written In Page
        /// 
        /// If this bit is set, the page has been written in, and it should be written back to mass storage.
        /// If it is zero, the page has not been modified and need not be rewritten.
        /// This bit is automatically set to one the first time a write occurs and then remains set.
        /// It is cleared by program (whenever a new page is brought from mass storage).
        /// </summary>
        const uint WIP_FLAG = 1 << 28;

        //internal uint[] PageTableEntry;
        //internal int maxPagingTables;

        public PagingTables(MMSType mmstype)
        {

            mmsType = mmstype; ;
            // Shadow memory
            // The memory requirements are as follows

            // Memory management MMS-1
            // Normal mode   : 4 page tables = 1 x 64 bit * 4 = 256 Words
            // Extended mode : 4 page tables = 2 x 64 bit * 4 = 512 Words

            // Memory management MMS-2
            // Normal mode   : 4  page tables = 1  x 64 bit * 4 = 256 Words
            // Extended mode : 16 page tables = 16 x 64 bit * 4 = 2048 Words
            if (mmsType == MMSType.MMS1)
            {
                shadowRam = new ushort[512];
                shadowRamAddress = 0xFE00;  // Start of Shadow Ram for MMS1
            }
            else
            {
                shadowRam = new ushort[2048];
                shadowRamAddress = 0xF800; // Start of Shadow Ram for MMS2
            }

            // Clear ShadowRam
            for (int i = 0; i < shadowRam.Length - 1; i++)
            {
                shadowRam[i] = 0;
            }
        }

        /// <summary>
        /// Convert a 16 bit pageTableEntry (as stored in memory) to a 32 bit PageTableEntry as used by the MMS
        /// Limitations: Can only convert standard page table, not extended page table.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        uint ConvertFrom16BitPTE(ushort value)
        {
            uint pte = (uint)((value & 0xFE00) << 16 | (value & 0x01FF));
            return pte;
        }


        /// <summary>
        /// Convert a 32 bit pageTableEntry (for MMS) to a 16 bit PageTableEntry (For memory)
        /// Limitations: Can only convert standard page table, not extended page table.
        /// </summary>
        /// <param name="pageTableEntry"></param>
        /// <returns></returns>
        ushort ConvertTo16BitPTE(uint pageTableEntry)
        {
            ushort res = (ushort)(((pageTableEntry & 0xFE00_0000) >> 16) | (pageTableEntry & 0x0000_01FF));
            return res;
        }


        private uint CalcPageTableAddress(uint address, bool SEXI)
        {
            uint pageTableAddress;
            if (SEXI)
            {
                // Extended, check if we have MM-1 or MM-II
                if (mmsType == MMSType.MMS1)
                {
                    // 4 page tables start at 177000 (0xFE00)					
                    pageTableAddress = ((address - 0xFE00) & 0x1FF) >> 1; // Divide by 2 (>>1) because each pagePageTableEntry is 2 words
                }
                else
                {
                    // 16 page tables start at 174000 (0xF800).
                    // PageTable 12 (in MMS2) is PageTable 0 (in MMS1) (12 = 0b1100 (4 bits) = 0b00 (2 bits)					
                    pageTableAddress = ((address - 0xF800) & 0x7FF) >> 1; // Divide by 2 (>>1) because each pagePageTableEntry is 2 words
                }

            }
            else
            {
                // Normal mode, 4 page tables, all start at 177400 (FF00)
                pageTableAddress = (address & 0x00ff); // 64 entries in each * 4 pages = 256 = 0xFF
            }


            return pageTableAddress;
        }


        /// <summary>
        /// Write to page tables
        /// </summary>
        /// <param name="address"></param>
        /// <param name="value"></param>
        /// <param name="SEXI"></param>
        public void Write(uint address, ushort value, bool SEXI)
        {
            if ((address < shadowRamAddress) || (address > 0xFFFF)) return;

            uint offset = address - shadowRamAddress;

            shadowRam[offset] = value;


            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                uint pageTableEntry;
                uint pageTableAddress = CalcPageTableAddress(address, SEXI);
                uint pageTable = pageTableAddress >> 6; // 6 bits pr pageTableEntry = 64 entries pr pagetable


                if (SEXI == false)
                {
                    pageTableEntry = ConvertFrom16BitPTE(value);
                }
                else
                {
                    if ((address & 0x01) == 0)
                    {
                        // Even address
                        pageTableEntry = (uint)(value << 16 | shadowRam[offset + 1]);
                    }
                    else
                    {
                        // Odd address
                        pageTableEntry = (uint)(shadowRam[offset - 1] << 16 | value);
                    }

                }
                Logger.Log($"PT W A={Numeric.Num2Str(address)} PT={pageTable} VPN={pageTableAddress & 0x3F} SEXI={SEXI}  V={Numeric.Num2Str(value)}=> 0x{pageTableEntry:X8} ({GetPageTableEntryDebugInfo(pageTableEntry, SEXI)})", Logger.LogLevel.Device);
            }
        }


        /// <summary>
        /// Read from shadow mem/pagetables.
        /// </summary>
        /// <param name="address"></param>
        /// <param name="SEXI"></param>
        /// <returns></returns>
        public ushort Read(uint address, bool SEXI)
        {
            ushort res;
            if ((address < shadowRamAddress) || (address > 0xFFFF)) return 0;

            uint offset = address - shadowRamAddress;

            res = shadowRam[offset];


            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                uint pageTableEntry;
                uint pageTableAddress = CalcPageTableAddress(address, SEXI);
                uint pageTable = pageTableAddress >> 6; // 6 bits pr pageTableEntry = 64 entries pr pagetable


                if (SEXI == false)
                {
                    pageTableEntry = ConvertFrom16BitPTE(res);
                }
                else
                {
                    if ((address & 0x01) == 0)
                    {
                        // Even address
                        pageTableEntry = (uint)(res << 16 | shadowRam[offset + 1]);
                    }
                    else
                    {
                        // Odd address
                        pageTableEntry = (uint)(shadowRam[offset - 1] << 16 | res);
                    }

                }
                Logger.Log($"PT R A={Numeric.Num2Str(address)} PT={pageTable} VPN={pageTableAddress & 0x3F} SEXI={SEXI}  V={Numeric.Num2Str(res)} <= 0x{pageTableEntry:X8} ({GetPageTableEntryDebugInfo(pageTableEntry, SEXI)})", Logger.LogLevel.CPU);
            }



            return res;

        }

        /// <summary>
        /// Calculate offset into ShadowRam array 
        /// </summary>
        /// <param name="pageTable"></param>
        /// <param name="VPN"></param>
        /// <param name="SEXI"></param>
        /// <param name="ptm"></param>
        /// <returns></returns>
        internal ushort GetPTShadowAddress(uint pageTable, uint VPN, bool SEXI, PageTableMode ptm)
        {
            uint offset = 0;

            if (SEXI)
            {
                // EXTENDED MODE
                switch (ptm)
                {
                    case PageTableMode.Four:
                        offset = shadowRamExtenedMode4pt - shadowRamAddress;
                        break;
                    case PageTableMode.Sixteen: // ONLY for MMS2
                        offset = shadowRamExtenedMode16pt - shadowRamAddress;
                        break;
                }

            }
            else
            {
                // Normal mode
                offset = shadowRamNormalMode4pt - shadowRamAddress;
            }

            uint pageTableAddress = (uint)((pageTable << 6) | VPN);
            if (SEXI)
            {
                // Extended mode, PTe is stored in 2x 16 bits memory addresses
                pageTableAddress = pageTableAddress << 1; // left shift1 == *2
            }
            pageTableAddress += offset;

            return (ushort)pageTableAddress;

        }
        /// <summary>
        /// Read the page table entry from RAM.
        /// 
        /// </summary>
        /// <param name="pageTable"></param>
        /// <param name="VPN"></param>
        /// <param name="SEXI">True when the paging system runs in extended mode (32 bit entries), false for 16 bit entries.</param>
        /// <param name="ptm">Four page tables or sixteen.</param>
        /// <returns></returns>
        internal uint GetPageTableEntry(uint pageTable, uint VPN, bool SEXI, PageTableMode ptm)
        {
            uint PTe = 0;

            if ((pageTable < 0) || (pageTable >= 16))
                Debug.Assert(false);


            int pageTableAddress = GetPTShadowAddress(pageTable, VPN, SEXI, ptm);

            if (SEXI)
            {
                PTe = (uint)(shadowRam[pageTableAddress] << 16 | shadowRam[pageTableAddress + 1]);
            }
            else
            {
                if (pageTable <= 3)
                {
                    // If we are in "standard" mode the RAM value is 16 bits so it needs to be converted to 32 bits PTe
                    // Also adjust for memory offset to where standard values are stored
                    PTe = ConvertFrom16BitPTE(shadowRam[pageTableAddress]);
                }
            }

            return PTe;

        }

        /// <summary>
        /// Update RAM from a PageTableEntry.
        /// Used when we update bits in the PTe, for example to set PageUsed (PGU)or PageWritten (PGW) bits
        /// </summary>
        /// <param name="pageTable"></param>
        /// <param name="VPN"></param>
        /// <param name="SEXI">True when the paging system runs in extended mode (32 bit entries), false for 16 bit entries.</param>
        /// <param name="ptm">Four page tables or sixteen.</param>
        /// <param name="PTe">Page Table Entry</param>
        /// <returns></returns>
        internal bool UpdatePageTableEntry(uint pageTable, uint VPN, bool SEXI, PageTableMode ptm, uint PTe)
        {
            if ((pageTable < 0) || (pageTable >= 16))
                Debug.Assert(false);

            int pageTableAddress = GetPTShadowAddress(pageTable, VPN, SEXI, ptm);

            if (SEXI)
            {
                shadowRam[pageTableAddress] = (ushort)(PTe >> 16);
                shadowRam[pageTableAddress + 1] = (ushort)(PTe);
            }
            else
            {
                // If we are in "standard" mode the RAM value is 16 bits so it needs to be converted from the 32 bits PTe
                // Also adjust for memory offset to where standard values are stored
                shadowRam[pageTableAddress] = ConvertTo16BitPTE(PTe);
            }

            return true;

        }

        /// <summary>
        /// Set bit 27 (PGU) to mark a page as used
        /// </summary>
        /// <param name="pageTable"></param>
        /// <param name="VPN"></param>		
        /// <param name="SEXI">True when the paging system runs in extended mode (32 bit entries), false for 16 bit entries.</param>
        /// <param name="ptm">Four page tables or sixteen.</param>
        /// <param name="PTe">The page table entry as it is now.</param>
        internal uint SetPageUsed(uint pageTable, uint VPN, bool SEXI, PageTableMode ptm, uint PTe)
        {
            //if ((pageTable < 0) || (pageTable >= 16))
            //	Debug.Assert(false);

            uint pageTableAddress = (pageTable << 6) | VPN;


            if ((PTe & PGU_FLAG) == 0)
            {
                PTe |= PGU_FLAG;
                UpdatePageTableEntry(pageTable, VPN, SEXI, ptm, PTe); // Update ShadowRam

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"PageTable PGU - PT={pageTable} VPN={VPN} =>  Entry=0x{PTe:X8} ({GetPageTableEntryDebugInfo(PTe, SEXI)})", Logger.LogLevel.CPU);
            }
            return PTe;
        }

        /// <summary>
        /// Set bit 28 (WIP) to mark a page as written
        /// </summary>
        /// <param name="pageTable"></param>
        /// <param name="VPN"></param>		
        /// <param name="SEXI">True when the paging system runs in extended mode (32 bit entries), false for 16 bit entries.</param>
        /// <param name="ptm">Four page tables or sixteen.</param>
        /// <param name="PTe">The page table entry as it is now.</param>
        internal uint SetPageWritten(uint pageTable, uint VPN, bool SEXI, PageTableMode ptm, uint PTe)
        {
            if ((pageTable < 0) || (pageTable >= 16))
                Debug.Assert(false);


            uint pageTableAddress = (pageTable << 6) | VPN;


            if ((PTe & WIP_FLAG) == 0)
            {
                PTe |= WIP_FLAG;
                UpdatePageTableEntry(pageTable, VPN, SEXI, ptm, PTe); // Update ShadowRam

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"PageTable WIP - PT={pageTable} VPN={VPN} =>  Entry=0x{PTe:X8} ({GetPageTableEntryDebugInfo(PTe, SEXI)})", Logger.LogLevel.CPU);

            }

            return PTe;
        }


        public string GetPageTableEntryDebugInfo(ulong PTe, bool SEXI)
        {
            string debugInfo = "";

            // Map to physical page			
            ushort PPN = 0;
            if (SEXI)
            {
                // Use lower 14-bit
                PPN = (ushort)(PTe & 0x3FFF);
            }
            else
            {
                // "normal" mode, use only the lower 9-bits
                PPN = (ushort)(PTe & 0x1FF);
            }

            PTe = PTe >> 16;

            if ((PTe & 1 << 15) != 0) debugInfo += "[WPM]";
            if ((PTe & 1 << 14) != 0) debugInfo += "[RPM]";
            if ((PTe & 1 << 13) != 0) debugInfo += "[FPM]";
            if ((PTe & 1 << 12) != 0) debugInfo += "[WIP]";
            if ((PTe & 1 << 11) != 0) debugInfo += "[PGU]";

            int ring = (int)((PTe >> 9) & 0x03);
            debugInfo += $"[R:{ring}]";

            debugInfo += $"[PPN:0x{PPN:X4}";

            return debugInfo;
        }
    }

}
