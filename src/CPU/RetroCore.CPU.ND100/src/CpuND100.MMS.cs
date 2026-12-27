//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//


//--
//#define IGNORE_MEMORY_PROTECTION // IGNORE MEMORY PROTECTION (for example WRITE in a page that has not a WRITE BIT)

#define ENABLE_BREAKPOINTS   // Might undefine this to improve performance when not debugging CPU or MMS (ie after all errors er removed, comment out this #define)
#define _DEGRADE_ // Enable ring-down trap

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.CPU.ND100.Registers;

/* Memory Management us needed to run the SINTRAN III/VSX (Virtual Storage) operating system. This is now standard on all ND-110 computers.
 
   An ND-110 running SINTRANS III/VSX offers the following features:
      * Two segments, each with 64KWords (128 KByte) virtual address range for each user, independent of physical memory capacity
      * Dynamic allocation/relocation of programs in memory
      * Memory Protection
      * Paging Mechanism
 
   For each program, a virtual address area of 64K words  is available, regardless of the size of ohelf physical storage.
   The physical storage available may be greater or smaller than this. The programmer doesn't have to worry about whether there is
   enough physical address space in storage when the program is to be run, or whether other programs are using that part of storage.

   In order to implement virtual storage, an "intelligent" addressing translation mechanism must be deployed.
   This mechanism is under the control of the operating system. Programs are written for a virtual machine with 64KWord storage.
   The operating system (SINTRAN III) uses the memory management to translate virtual addresses into physical addresses.

 */
namespace RetroCore.CPU.ND100
{
    public partial class CpuND100 : CpuBase
    {

        readonly int MAX_MEMORY = 0xFF_FFFF; // 8 MWords / 16 MBytes (actually, max memory is 16MW/32MB because if 24 bits adressing. But I have never seen any machine with this memory configuration)

        /// <summary>
        /// This flag is updated after every level change to flag if we have had a RTC interrupt.
        /// THis is to help the sync of ND-110 testing. Not used during normal emulation, only for debugging nd-110 microcodes by comparing results
        /// </summary>
        public bool RtcClockHappened { get; set; }


        [Flags]
        public enum AccessMode
        {
            READ = 1 << 0,
            WRITE = 1 << 1,
            FETCH = 1 << 2,
            READ_FETCH = READ | FETCH
        }

        public enum WriteMode
        {
            MSB,
            LSB,
            WORD
        }

        /// <summary>
        /// Page table
        /// If the program counter (P) us
        /// </summary>
        public enum PageTable
        {
            StandardPageTable,
            AlternativePageTable
        }


        internal enum PageTableMode
        {
            Four,
            Sixteen

        }
        /// <summary>
        /// Map a 16 bit virtual address to a 16, 19 or 24 bit physical address depending on configuration.
        /// Also does memory protection
        /// </summary>
        /// <param name="virtualAddress">A 6 bit virtual address</param>
        /// <param name="pt">Selects adress mapping</param>
        /// <returns>Up to 24-bit phyical address. Or -1 on errror</returns>
        public int mapVirtualToPhysical(uint virtualAddress, AccessMode am = AccessMode.READ, PageTable pt = PageTable.StandardPageTable)
        {

            virtualAddress = virtualAddress & 0xFFFF; // Make sure its no more than 16-bits
            byte pageTable = 0;

            // Read PCR for the current level and calculate the ring we are executing the code under.
            ushort pcr = regs.PCR[regs.PIL]; // Read out the Page Control Register for the current level
            byte ring = (byte)(pcr & 0x03);  // 2 lower bits of the PCR is the Ring the current level is using


            // Ring 3 is the most powerfull, and for Ring 3 RAM will always be in the shadow of PageTable RAM
            if ((ring == 3) && (IsAddressShadowMemory(virtualAddress, false)))
            {
                return (int)virtualAddress; // Read/WritePhysical will handle the actual access to shadow memory
            }

            /*

			The paging system maps the 16-bit virtual address from the address arithmetic into a physical address.
			The number of bits in the physical address depends on whether the "normal" (19-bit NORD10/S compatible) mode is used.
			If paging isnt enabed, virtual address maps directly to physical address - a 16 bit address


			16-bit Virtual Address
			+----------+-------+
			| 15 -  10 | 9  - 0|
			+----------+-------+
			|   VPN    | DIP   |
			+----------+-------+

			To address any location within a 1K address space, 10 address bits are required.
			These bits are refered as the displacement within a page (DIP).
			The most significant part of the virtual address (bits 10-15) us used as an address slection on the 64 locations in the page table.
			These six bits are referred to as the Virtual Page Number (VPN)


			*/

            // If memory management is not enabled, don't use mapping (physical = virtual)
            if (regs.PONI == false)
                return (int)(virtualAddress & 0xFFFF);


            // Calculate VPN and DIP
            uint DIP = virtualAddress & 0x3FF; // lower 10 bites - Displacement
            uint VPN = (virtualAddress >> 10) & 0x3f; // upper 6 bits - Virtual Page number

            PageTableMode ptm = PageTableMode.Four; // Default to four pagetables



            // Find PageTable Number and identify if we have the optional 16 page-table mode
            if ((regs.currentRegisters.STS.PTM) && (pt == PageTable.AlternativePageTable))
            {
                if ((pcr & 1 << 2) != 0 && (mmsType == MMSType.MMS2))
                {
                    // Sixteen page table mode
                    pageTable = (byte)((pcr >> 7) & 0xF); // AlternativePageTable - 16x
                    ptm = PageTableMode.Sixteen;
                }
                else
                {
                    // Four page table mode
                    pageTable = (byte)((pcr >> 7) & 0x03); // AlternativePageTable - 4x
                    ptm = PageTableMode.Four;
                }
            }
            else
            {
                if ((pcr & 1 << 2) != 0 && (mmsType == MMSType.MMS2))
                {
                    // Sixteen page table mode
                    pageTable = (byte)((pcr >> 11) & 0xF); // PageTable - 16x
                    ptm = PageTableMode.Sixteen;
                }
                else
                {
                    // Four page table mode
                    pageTable = (byte)((pcr >> 9) & 0x03); // PageTable - 4x
                    ptm = PageTableMode.Four;
                }
            }


            // Find the PageTableEntry, PTe
            uint pageTableEntry = regs.pagingTables.GetPageTableEntry(pageTable, VPN, regs.SEXI, ptm);

            // Check for page protection
            if (!checkPageProtection(VPN, pageTable, pageTableEntry, pt, am, virtualAddress))
            {
                // We should never get here, but added a return statement anyway! (Will end up here if interrupts are disabled?)
                return -1;
            }


            byte pageTableRing = (byte)((pageTableEntry >> 25) & 0x03);

            //if ((pageTableRing != ring) && (am == AccessMode.FETCH))
            //	Debug.WriteLine("woot");

            // Degrade ?
            // If a program in ring 3 executes instructions assigned to rings 0,1 or 2, its ring number is reduced accordingly.
            // Such accessess are detected by hardware which automatically changes the ring number in the PCR register for the current program level.
            // NB! This degrading only occurs when lower ring instruction codes are executed, but not when data is accessed
#if _DEGRADE_
            if ((am.HasFlag(AccessMode.FETCH)) && (pageTableRing < ring) && (ring == 3)) // ?? => && (regs.PIL!=0))
            {

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"[{regs.PIL}] Ring Downgrade Trap. From  Ring={ring} to PT-Ring={pageTableRing} Accessmode ={am} PGS={Numeric.Num2Str(regs.PGS)} PageTable={pageTable} VPN={VPN} PageTableEntry=0x{pageTableEntry:X8}", Logger.LogLevel.CPU);

                // Degrade!
                ring = pageTableRing;

                regs.PCR[regs.PIL] = (ushort)(regs.PCR[regs.PIL] & 0xFFFC); // Clear ring bits in PCR		
                regs.PCR[regs.PIL] = (ushort)(regs.PCR[regs.PIL] | ring); // Set bit 0-1 in PCR to the current ring level
            }
#endif



            #region Ring Protection Check
            // Check for Ring Protection
            // INFO: For the ND CPU Ring 3 is most powerfull, ring 0 least powerfull.
            // If the current level has a "ring level" that is smaller than the ring level on the page, generate a fault
            //
            // The ring bits of the appropriate PCR are compared with the ring bits of the appropriate page table entry.
            // The PCR ring bits should always be greater than or equal to the PT ring bits. If not, an internal interrupt (MPV) will be generated.
            if (!(ring >= pageTableRing))
            {
                // Update PGS
                UpdatePGS(pageTable, VPN, am);

                if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                    Logger.Log($"[{regs.PIL}] Ring Protection Violation. Ring={ring} PTRing={pageTableRing} Accessmode={am} PGS={Numeric.Num2Str(regs.PGS)} PT={pageTable} VPN={VPN} PTe=0x{pageTableEntry:X8}", Logger.LogLevel.Device);

                InternalInterruptLvl14(InternalInterrupt.MEMORY_PROTECTION_VIOLATION, pageTable, regs.PC); // (Ring) Memory Protection Violation, will throw CPUException

                // We should never get here, but added a return statement anyway! (Will end up here if interrupts are disabled?)
                return -1;
            }
            #endregion Ring Protection Check



            // Map to physical page			
            ushort PPN = 0;
            if (regs.SEXI)
            {
                // Use lower 14-bit
                PPN = (ushort)(pageTableEntry & 0x3FFF);
            }
            else
            {
                // "normal" mode, use only the lower 9-bits
                PPN = (ushort)(pageTableEntry & 0x1FF);
            }

            // Calculate physical address
            uint physicalAddress = (uint)((PPN << 10) | DIP);

            bool outOfRange = false;


            if (physicalAddress > MAX_MEMORY)
            {
                //Debug.Assert(false); // Should be impossible, there must be something wrong with the content in the pageing tables
                outOfRange = true;
            }

            if (!outOfRange)
            {
                // Check if physical memory is actually present at this address.
                //
                // This used to be done by issuing a real read inside a try/catch and treating the
                // bus's "Unmapped memory" exception as absence. That cost a full memory read plus
                // exception-driven control flow on EVERY translated access, and - because the read
                // went through the same bus path as a genuine access - it was indistinguishable from
                // real traffic in a memory trace (it aliased exactly onto the read-modify-write that
                // byte instructions legitimately perform on the same address).
                //
                // IsAddressMapped answers the same question directly from the bus's mapping table:
                // no read, no exception, no trace pollution. Underlying memory is byte addressed and
                // ND memory is 16 bits wide, hence the <<1.
                if (!SystemBus.IsAddressMapped((uint)(physicalAddress << 1)))
                    outOfRange = true;
            }

            if (outOfRange)
            {
                UpdatePGS(pageTable, VPN, am);

                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"[{regs.PIL}] Memory out of range. Ring={ring} PTRing={pageTableRing} Accessmode ={am} PGS={Numeric.Num2Str(regs.PGS)} PageTable={pageTable} PageTableAddress={Numeric.Num2Str(VPN)} PageTableEntry=0x{pageTableEntry:X8}", Logger.LogLevel.CPU);

                int PEA = (ushort)(physicalAddress & 0xFFFF); // Lower 16 bits of physical memory
                int PES = (ushort)(physicalAddress >> 16 & 0xFF); // Upper 8 bits of physical memory

                // Set and LOCK regs
                regs.SetPEA((ushort)PEA); //  set 16 least significant address bits 
                regs.SetPES((ushort)PES);


                InternalInterruptLvl14(InternalInterrupt.MEMORY_OUT_OF_RANGE, regs.PC, physicalAddress); //Interrupt Level 9=MOR (Memory out of range)

                // We should never get here, but added a return statement anyway! (Will end up here if interrupts are disabled?)
                return -1;
            }
            else
            {
                // Mark page used
                pageTableEntry = regs.pagingTables.SetPageUsed(pageTable, VPN, regs.SEXI, ptm, pageTableEntry);
                if (am == AccessMode.WRITE)
                {
                    // Mark page as "written to" (so SINTRAN knows it need to store it to disk before removing page from memory)
                    pageTableEntry = regs.pagingTables.SetPageWritten(pageTable, VPN, regs.SEXI, ptm, pageTableEntry);
                }
            }




            // Return physical address
            return (int)physicalAddress;
        }

        private enum MemoryType
        {

            Unknown,

            /// <summary>
            /// KMPM5 (0x04) for MPM memory
            /// </summary>
            MultiPortMemory5 = 0x04,


            /// <summary>
            /// KMECCR = Local RAM
            /// 0x08
            /// </summary>
            LocalRAM = 0x08,

        }



        public void CheckWriteECCR(uint address)
        {
            // Per-physical-address store-on-write: a write recomputes THIS word's ECC - bad
            // if a simulate bit is armed, good (cleared) otherwise - independent of other
            // words. Must be per-address (see Registers.ECLatch), not the single ECBits
            // global, otherwise a latched error is consumed by the next unrelated local read.
            ushort bits = 0;
            if ((regs.ECCR & ECCRFlags.SimulateErrorBit0) != 0) bits |= 1 << 0;
            if ((regs.ECCR & ECCRFlags.SimulateErrorBit15) != 0) bits |= 1 << 15;
            if ((regs.ECCR & ECCRFlags.SimulateErrorBit6) != 0) bits |= 1 << 6;

            if (bits != 0) regs.ECLatch[address] = bits;
            else regs.ECLatch.Remove(address);
        }

        /// <summary>
        /// Read physical memory with ECCR check
        /// (simulated, we only check the ECCR bits and raise ECCR interrupt)
        ///
        /// Check ECCR (Error Correction Control Register) and trigger memory parity error interrupt if needed.
        /// Only triggers for local RAM memory (KMECCR = 0x08) when ECCR test sequence is active.
        /// </summary>
        /// <param name="physicalAddress"></param>
        public void CheckReadECCR(uint physicalAddress, AccessMode accessMode)
        {
            // Return is ECC is disabled
            if ((regs.ECCR & ECCRFlags.DisableECC) != 0) return;

            // Per-address latch from a prior local write (see Registers.ECLatch) - replaces the
            // single ECBits global so an unrelated read cannot consume another word's error.
            ushort latched = regs.ECLatch.TryGetValue(physicalAddress, out ushort latchedBits) ? latchedBits : (ushort)0;


            int errorCode = 0;

            // Count the simulated ECC errors from EITHER source:
            //  (a) the LIVE ECCR simulate bits  - deterministic capture-on-read (TPE test 11), and
            //  (b) the LATCHED regs.ECBits      - stored by a prior LOCAL write (SINTRAN's LOCAL/MPM5
            //      probe writes with the simulate bit set, then clears it before reading back).
            // Real hardware stores the bad ECC on the write and detects it on the read regardless of the
            // current ECCR setting, so we must honour the latch even once the live bits have been cleared.
            int eccErrors = 0;
            if (((regs.ECCR & ECCRFlags.SimulateErrorBit0) != 0) || ((latched & (1 << 0)) != 0))
            {
                eccErrors++; // Simulated error in bit 0
                errorCode = 3; // Bit 0 error code (octal 3 = 0x03)
            }

            if (((regs.ECCR & ECCRFlags.SimulateErrorBit15) != 0) || ((latched & (1 << 15)) != 0))
            {
                eccErrors++; // Simulated error in bit 15
                errorCode = 0x1C; // Bit 15 error code (octal 34 = 0x1C)
            }

            if (((regs.ECCR & ECCRFlags.SimulateErrorBit6) != 0) || ((latched & (1 << 6)) != 0))
            {
                eccErrors++; // Simulated error in bit 6
                errorCode = 0x0D; // Bit 6 error code (octal 15 = 0x0D)
            }

            // When a memory read access is performed, the stored ECC code is compared with a newly generated ECC code.
            // If the two ECC code are different, an error has occured.
            if (eccErrors == 0) return;

            // Calculate PEA (Parity Error Address) - lower 16 bits of physical address
            int PEA = (ushort)(physicalAddress & 0xFFFF);

            // Calculate PES (Parity Error Status) - upper 8 bits of physical address

            // PES Register Structure (bits 15-0):
            //   Bit 15: FETCH - Error occurred during instruction fetch/EXAM/DEPOSIT
            //   Bit 14: DMA   - Error occurred during DMA reference
            //   Bit 13: FATAL - Multiple error (non-correctable)
            //   Bits 12-8: Error code field (5 bits)
            //     Bit 12: Pulled high (always 1) per ND-120 schematics
            //     Bit 11: Pulled high (always 1) per ND-120 schematics
            //     Bit 10: CORR_n (correction signal from SIP1M RAM chips)
            //     Bit 9:  HIERR (high error signal)
            //     Bit 8:  LOERR (low error signal)
            //   Bits 7-0: Upper 8 bits of physical address (LBD23-LBD16)
            int PES = (ushort)(physicalAddress >> 16 & 0xFF);

            if ((accessMode & AccessMode.FETCH) != 0)
            {
                PES |= 1 << 15;
            }


            // Calculate error code based on which ECCR simulation bit is set
            // Error codes are hardware-specific values from ECC logic (referenced from error table Figure 2.18, page 2-51 in ND-06.014.02)
            // These values represent the hardware signal patterns from the ECC correction network:
            // - Bit 0 error:  3 (octal) = 0x03 = binary 00011 → sets bits 8-9 (LOERR + HIERR)
            // - Bit 15 error: 34 (octal) = 0x1C = binary 11100 → sets bits 8-12 (all 5 error code bits)
            // - Bit 6 error:  15 (octal) = 0x0D = binary 01101 → sets bits 8, 10, 11 (LOERR + CORR_n + bit 11)
            //
            // NOTE: According to ND-120 schematics analysis, bits 11-12 are "pulled high" (always 1).
            //       The current implementation does NOT set these bits - this may need to be corrected.
            //       Expected behavior: PES |= (errorCode << 8) | (1 << 11) | (1 << 12);



            // Trigger ECCR check
            if (eccErrors == 1)
            {
                // If only one bit (data or ECC code) is in error, that bit is corrected. If two or more bits are in error, the error is not correctable.
                // If ECCR is not configured to trigger on all errors, just clear the error bits and return (simulate that the error was corrected without triggering an interrupt)
                if ((regs.ECCR & ECCRFlags.EnableParityInterruptOnAllErrrors) == 0)
                {
                    regs.ECLatch.Remove(physicalAddress); // consume this word's latch
                    return;
                }
                else
                {
                    // If the two ECC code are different, an error has occured. If only one bit (data or ECC code) is in error, that bit is corrected.
                    // Single bit error - set error code in PES bits 8-12
                    // Errorcodes ref table 11 page 130 in Chapter 5 in "Norsk Data ND-06.026.1 ND-110 Functional Description"

                    // Error code has been set in the beginning of this function
                }

            }
            else if (eccErrors > 1)
            {
                // If two or more bits are in error, the error is not correctable.
                // Multiple bit error == FATAL ERROR (If two or more bits are in error, the error is not correctable)
                PES |= 1 << 13; // Set FATAL ERROR bit (bit 13) - error code doesnt contain any meaningufl information

                // Error code has been set in the beginning of this function, and are wrong. Overwrite with an undefined one
                // No error code for multiple bit errors (error code field should be 0 or undefined)
                errorCode = 0x1F; // Set error code to all 1s (octal 37 = 0x1F) to indicate multiple bit error (non-correctable)
            }


            PES |= ((errorCode & 0x1F) << 8); // Set error code in PES bits 8-12


            // Set and LOCK PEA and PES registers
            // When the error condition occurs, the content of PES and PEA is locked and not released until TRA PEA is executed.
            regs.SetPEA((ushort)PEA);
            regs.SetPES((ushort)PES);

            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
            {
                Logger.Log($"Memory Parity Fault! Bits={eccErrors} ErrorCode={errorCode:X} PhysicalAddress={Numeric.Num2Str(physicalAddress)} AccessMode={accessMode} ECCR={Numeric.Num2Str((ushort)regs.ECCR)}", Logger.LogLevel.Device);
            }

            // Consume this word's per-address latch (the read corrects/clears its bad ECC).
            regs.ECLatch.Remove(physicalAddress);

            // Trigger internal interrupt level 14 - NEVER set IIC directly!
            InternalInterruptLvl14(InternalInterrupt.MEMORY_PARITY_ERROR, physicalAddress, regs.PC);
        }



        /// <summary>
        /// Check ECCR (Error Correction Control Register) and trigger memory parity error interrupt if needed.
        /// Only triggers for local RAM memory (KMECCR = 0x08) when ECCR test sequence is active.
        /// </summary>
        /// <param name="physicalAddress">Physical memory address (word address)</param>
        /// <param name="accessMode">Access mode (READ, WRITE, or FETCH)</param>
        private void CheckECCR(uint physicalAddress, AccessMode accessMode)
        {
            // ============================ HOT PATH GUARD ============================
            // Called on EVERY physical read AND write. In normal operation NO memory error is being
            // simulated, so bail on a single cheap register-mask test before anything else. Only the ND
            // ECC diagnostic and SINTRAN's LOCAL/MPM5 probe ever set these ECCR simulate-error bits, so
            // real workloads pay just this one compare-and-return.
            //
            // Also pass through while a bad ECC is LATCHED (regs.ECBits != 0) even after the diagnostic
            // has cleared the live simulate bits: real hardware STORES the bad ECC on write and DETECTS
            // it on the later read regardless of the current ECCR setting. SINTRAN's probe does exactly
            // that (write with simulate set -> clear simulate -> read back), so the guard must not bail
            // on a cleared live mask when a latch is pending, or the read never reaches detection and
            // local RAM is misclassified as MPM5.
            if ((regs.ECCR & Registers.ECCRFlags.SimulateErrorMask) == 0 && regs.ECLatch.Count == 0)
                return;

            // Beyond here the ECC test sequence is active (rare); fuller checks are allowed to cost more.
            if (SystemBus == null)
                return;

            // NOTE: do NOT bail here on DisableECC (ECCR bit 3). The CONFIGURATION diagnostic arms the
            // per-bank probe by WRITING with ECCR = SimulateErrorBit0 + DisableECC (val 0011B/0x09), which
            // must STILL latch the simulated bad ECC on the write; it then CLEARS bit 3 (ECCR 0004) before
            // the READ so the detection fires. The read path's own DisableECC guard lives in CheckReadECCR
            // (correct - it gates DETECTION, not the write latch). A DisableECC early-return HERE (added in
            // the 84a5634c1 rewrite) blocked the write latch, so ECBits never got set and every local bank
            // read back as MPM5. The working b1b08a83e code had no DisableECC check in this shared gate.

            // Only LOCAL RAM carries ECC - classify by WORD physical address (NOT byte).
            // WHY word, not physicalAddress<<1: FindMemoryBank checks the foreign banks
            // (ND-500 MPM @ byte 0x420000 type KMPM5=0x04, Ethernet-II @ byte 0x200000
            // type 0x10) BEFORE local RAM, and those banks are keyed on their BYTE base
            // addresses. If we double a local word address here, a sufficiently high local
            // word (>= 0x100000) lands inside the Ethernet/MPM byte windows and FindMemoryBank
            // returns the FOREIGN type - so SINTRAN's LOCAL-vs-MPM5 probe (OPPSTART/MPM4MAP,
            // which infers "local" from the ECC parity interrupt firing) sees local RAM as
            // MPM5 and mis-maps its shared-memory window. Commit b1b08a83e established the
            // word-address form specifically to make that ND-500 detection correct; a
            // speculative <<1 (84a5634c1) regressed it. DO NOT re-add the shift here.
            MemoryType mt = (MemoryType)SystemBus.GetMemoryType(physicalAddress);
            if (mt != MemoryType.LocalRAM)
                return;

            if (accessMode == AccessMode.WRITE)
            {
                // STORE-ON-WRITE latch. On real hardware the simulated bad ECC is stored on the write
                // and detected on the subsequent read. SINTRAN's LOCAL-vs-MPM5 probe relies on this:
                // it writes with the simulate bit set (which - because of the LocalRAM gate above - only
                // latches for LOCAL memory), then reads back; parity firing on the read => LOCAL, silence
                // => MPM5. Our capture-on-read rewrite (84a5634c1) had made the write a no-op, so any page
                // probed by write-then-clear-then-read looked like MPM5. Restored from b1b08a83e.
                CheckWriteECCR(physicalAddress);
                return;
            }

            if (accessMode == AccessMode.READ || accessMode == AccessMode.FETCH)
            {
                // DETECT-ON-READ. CheckReadECCR fires the level-14 parity interrupt if EITHER a prior
                // LOCAL write latched the error (regs.ECBits - serves SINTRAN's probe) OR the live ECCR
                // simulate bit is still set (the deterministic capture-on-read path TPE test 11 relies
                // on; the PEA/PES lock held until TRA PEA preserves the first captured address).
                CheckReadECCR(physicalAddress, accessMode);
            }
        }


        private void UpdatePGS(uint pageTable, uint VPN, AccessMode am, bool permitViolation = false)
        {
            // Calculate PGS value
            ushort tmpPGS = (ushort)((pageTable << 6) | VPN);

            // Memory management interrupt occurred during an instruction fetch, set bit 15
            if (am.HasFlag(AccessMode.FETCH))
            {
                if (am.HasFlag(AccessMode.READ)) // read_fetch/read indirect
                {
                    // READ_FETCH!
                    //
                    // Indirect read - used during calculation of "c address"
                    // Its not a FETCH exception (As it occurs AFTER the fetch has occurred)

                    // Log it, as it is a VERY rare happening - but if not handled correct SINTRAN boot will crash!
                    Logger.Log($"PGS update on Indirect read (READ_FETCH) PT={pageTable} VPN={VPN}  Accessmode={am} PGS={Numeric.Num2Str(regs.PGS)}", Logger.LogLevel.Device);
                }
                else
                {
                    tmpPGS |= (1 << 15);
                }

            }

            // Permit violation (read, write, fetch protect system)
            if (permitViolation)
                tmpPGS |= (1 << 14);

            // "try" to set the PGS value. It may be locked
            regs.SetPGS(tmpPGS);
        }

        /// <summary>
        /// Check if we have access to memory. A faulty access will generat an exception
        /// </summary>
        /// <param name="VPN"></param>
        /// <param name="pageTable"></param>
        /// <param name="pageTableEntry"></param>
        /// <param name="pt"></param>
        /// <param name="am"></param>
        /// <exception cref="CPUException"></exception>
        private bool checkPageProtection(uint VPN, byte pageTable, ulong pageTableEntry, PageTable pt, AccessMode am, uint virtualAddress)
        {
            ulong accessBits = 0;
            ulong pfMask = 7L << 29;
            string pageDebugDescription = "";


            if (am.HasFlag(AccessMode.READ))
            {
                // RPM(Read Permit bit)
                accessBits |= 1L << 30;
            }
            ;

            if (am.HasFlag(AccessMode.WRITE))
            {
                // WPM (Write Permit bit)
                accessBits |= 1L << 31;
            }
            ;

            if (am.HasFlag(AccessMode.FETCH))
            {
                // FPM(Fetch Permit bit)
                accessBits |= 1L << 29;
            }
            ;


            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                pageDebugDescription = regs.pagingTables.GetPageTableEntryDebugInfo(pageTableEntry, regs.SEXI);


            // Page 89 (Chapter 3) in ND-110 Functional Description
            // If the combination of WPM, RPM and FPM are all zero, this is interpreted as page not in memory and will generate an internal interrupt as page fault
            if ((pageTableEntry & pfMask) == 0)
            {

                // PGS bit 14 (PM) MUST be TRUE here, even on a not-present page.
                // DO NOT CHANGE to false. VALIDATED against the ND TPE paging
                // diagnostic (PAGING-C02:TEST, test 6 "PAGE FAULT interrupt",
                // Extended mode) AND confirmed byte-for-byte against the nd100x
                // reference emulator (src/cpu/cpu_mms.c:668, which carries the same
                // "DO NOT CHANGE (true)" guard):
                //   PM = true  -> paging tests 1-11 all pass.
                //   PM = false -> test 6 aborts, reporting "Ring violation instead
                //                 of permit violation" on every P-relative/indirect
                //                 access, because the diagnostic decodes PGS PM=0 as
                //                 a ring violation.
                //
                // The earlier PM=false here (bug #002, BSD kernel team, citing
                // ND-60.062.01 p.25) is exactly the change nd100x tried and REVERTED:
                // it broke TPE test 6. A kernel that must tell "page not mapped" from
                // "mapped but access denied" reads the INTERRUPT CODE, not PGS PM --
                // this branch raises PAGE_FAULT (IIC=3) while the access-denied branch
                // below raises MEMORY_PROTECTION_VIOLATION (IIC=2), so that
                // distinction is preserved regardless of the PM bit.
                UpdatePGS(pageTable, VPN, am, true);   // page not present: PM=1 (hardware/TPE + nd100x validated)
                Logger.Log($"Page Fault! VirtualAddress={Numeric.Num2Str(virtualAddress)} PT={pageTable} VPN={VPN} PTe={pageTableEntry:X8} ({pageDebugDescription}) Accessmode={am} PGS={Numeric.Num2Str(regs.PGS)} PAGE NOT IN MEMORY ", Logger.LogLevel.CPU);

                InternalInterruptLvl14(InternalInterrupt.PAGE_FAULT, pageTable, regs.PC); // Page Fault

                // Ends up here if Interrupt is not caught.
                return false;
            }

            // Check is accessbit (or bits) is set, if so the AND will return a none zero value. A zero means no acccess
            if ((pageTableEntry & accessBits) == 0)
            {


                if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                    Logger.Log($"Memory protection Violation. Accessmode ={am} PGS={Numeric.Num2Str(regs.PGS)} PT={pageTable} VPN={VPN}  PTe={pageTableEntry:X8} ({pageDebugDescription}) {am} ACCESS DENIED", Logger.LogLevel.CPU); // 0x08 for the PTE

#if IGNORE_MEMORY_PROTECTION
				if (Logger.IsLogEnabled(Logger.LogLevel.Device))
					Logger.Log($"Memory protection Violation - !! IGNORED !!", Logger.LogLevel.Device);

				return false;

#else


                // PGS bit 14 (PM) is correctly TRUE here.
                // The page IS present (at least one of WPM/RPM/FPM is set), but the
                // specific access mode requested is not permitted by the page table entry.
                // This IS a genuine permit violation, so PM=1 is correct.
                // Triggers IIC=2 (memory protection violation).
                UpdatePGS(pageTable, VPN, am, true);

                InternalInterruptLvl14(InternalInterrupt.MEMORY_PROTECTION_VIOLATION, pageTable, regs.PC); // Memory Protection Violation

                // Ends up here if Interrupt is not caught.
                return false;
#endif
            }

            // No errors :-)
            return true;
        }


        /* 		   
			ND-100 Page tables - Page 2-30, chapter 2.3.4 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
			ND-110 Page tables - Page 99, Norsk Data ND-06.026.1 EN ND-110 Functional Description_OCR.pdf

			The shadow memory is a number of reserved memory addresses.

			These memory addresses are used to access the page tables in the same way as the rest of the memory. 
			These reserved addresses are called shadow memory because it lies in the shadow of the main memory and is inaccessible for users on rings 0, 1 and 2.
			For ring 3 users or when paging is off however, main memory lies in the shadow and is inaccessible.

			Figure 2.11 shows the shadow memory layout.

			The topmost locations in the 64 K virtual address space are reserved for page table access.			
				* In normal mode	(4 PTs) 1 x 64 x 4 = 256 words 
				* In extended mode  (4 PTs) 2 x 64 x 4 = 512 words
				* In extended mode (16 PTs) 2 x 64 x 4 = 512 2048 words (MMS-2 only!)

			The following octal addresses are hence reserved:

							Normal Mode			Extended mode		Extended Mode - 16 Tables (MMS-2)
							-------------		--------------		----------------------------------
			Page Table 0 -	177400-177477		177000-177177		174000-174177
			Page Table 1 -	177500-177577		177200-177377		174200-174377
			Page Table 2 -	177600-177677		177400-177577		174400-174577
			Page Table 3 -	177700-177777		177600-177777		174600-174577  (continues to PageTable 15.. at 177600-177777)


			In normal mode only 16 bits of each page table entry’s 32 bits are used. Therefore only one shadow memory word is read/written to fill one page table entry.
			In extended mode 21 of the 32 page table entry’s bits are used. This means that two shadow memory words are read/written to fill one page table entry.
		*/

        /// <summary>
        /// Check if PageTables are in ShadowMemory
        /// </summary>
        /// <param name="addr"></param>
        /// <returns></returns>
        bool IsAddressShadowMemory(uint addr, bool privileged)
        {
            ushort pcr = regs.PCR[regs.PIL];
            int ring = pcr & 0x03;
            bool mms2Enabled = ((pcr & 1 << 2) != 0); // Is MMS-2 with 16-page-tables enabled on this PCR level ?

            if ((ring == 3) || (regs.PONI == false) || privileged)
            {
                if (regs.SEXI == true)
                {
                    if ((this.mmsType == MMSType.MMS2) && mms2Enabled)
                    {
                        if ((addr >= 0xF800) && (addr <= 0xFFFF)) // SEXI enabled and Memory between 0174000 and 0177777
                            return true;
                    }
                    else
                    {
                        if ((addr >= 0xFE00) && (addr <= 0xFFFF)) // SEXI enabled and Memory between 0177000 and 0177777
                            return true;
                    }
                }
                else
                {
                    if ((addr >= 0xFF00) && (addr <= 0xFFFF))  // SEXI disabled and Memory between 0177400 and 0177777
                        return true;

                }
            }


            return false;
        }

        /// <summary>
        /// Read word from memory ND memory
        /// </summary>
        /// <param name="virtualAddress"></param>
        /// <param name="pt"></param>
        /// <returns></returns>
        public int ReadVirtualMemory(uint virtualAddress, PageTable pt)
        {
#if ENABLE_BREAKPOINTS
            if (IsBreakpoint(virtualAddress, BreakpointType.VirtualMemoryRead))
            {
                Logger.Dbg($"Virtual Memory READ breakpoint at {Numeric.Num2Str(virtualAddress)}  PC={Numeric.Num2Str(regs.PC)}");
                Debugger.hitBreakpoint = true;
            }
#endif
            int pa = mapVirtualToPhysical(virtualAddress, AccessMode.READ, pt);
            if (pa == -1)
            {
                Logger.Dbg("Memory Protection!! But it wasnt catchedd. Should have been aborted!", Logger.LogLevel.Machine);
                return 0x00; // In case we hade a Memory Protection but it wasnt catched = Memory Management disabled
            }

            int rvValue = ReadPhysicalMemory((uint)pa);

            // DIAGNOSTIC: LOGICAL READ watch (see DiagLogReadAddr in CpuND100.cs).
            //
            // The write watch answers "who wrote this"; this answers "what did the reader actually
            // get, and from WHICH physical cell". Both halves are needed because a logical address
            // is not one location: MEASURED 2026-09-07, logical 0o76 resolved to FOUR different
            // physical cells in a single run, and logical 0o66064 was two different code pages.
            //
            // WHY (B12): the check `LDA ,B -44` at PA=0o23722064 loads ZERO on both of its two
            // executions and answers 153B. Every attempt to explain that by watching WRITES failed,
            // because the writes seen were to cells that may not be the one the check reads. This
            // records the read itself - value AND cellPA - which is the one measurement that
            // cannot be misattributed.
            if (virtualAddress == DiagLogReadAddr
                && (DiagLogReadPil < 0 || regs.PIL == DiagLogReadPil))
            {
                DiagLogReadHits++;
                if (DiagLogReadLog.Count < DiagLogReadMax)
                {
                    DiagLogReadLog.Add(
                        $"logr @0o{System.Convert.ToString((int)virtualAddress, 8)}"
                        + $" cellPA=0o{System.Convert.ToString(pa, 8)}"
                        + $" PC=0o{System.Convert.ToString(regs.PC, 8)}"
                        + $" pcPA={(DiagTranslatePcSafe((ushort)regs.PC) is int _rpa && _rpa >= 0 ? "0o" + System.Convert.ToString(_rpa, 8) : "?")}"
                        + $" PIL={regs.PIL}"
                        + $" B=0o{System.Convert.ToString((ushort)regs.currentRegisters.B, 8)}"
                        + $" got=0o{System.Convert.ToString(rvValue, 8)}");
                }
            }

            return rvValue;
        }



        /// <summary>
        /// Read indirect word from memory ND memory
        /// Similar to READ, but has a special  security handling: Indirect addresses may be taken both from pages which have F=1 and from pages having  R = 1
        /// </summary>
        /// ND-06.026.1 EN, Page 88
        /// <param name="virtualAddress"></param>
        /// <param name="pt"></param>
        /// <returns></returns>
        public int ReadIndirectVirtualMemory(uint virtualAddress, PageTable pt)
        {
#if ENABLE_BREAKPOINTS
            if (IsBreakpoint(virtualAddress, BreakpointType.VirtualMemoryRead))
            {
                Logger.Dbg($"Virtual Memory READ breakpoint at {Numeric.Num2Str(virtualAddress)}  PC={Numeric.Num2Str(regs.PC)}");
                Debugger.hitBreakpoint = true;
            }
#endif
            int pa = mapVirtualToPhysical(virtualAddress, AccessMode.READ_FETCH, pt);
            if (pa == -1)
            {
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return 0x00; // In case we hade a Memory Protection but it wasnt catched = Memory Management disabled
            }

            return ReadPhysicalMemory((uint)pa);
        }



        /// <summary>
        /// FETCH instruction from ND Memory (ie read memory for execution)
        /// </summary>
        /// <param name="virtualAddress"></param>
        /// <param name="pt"></param>
        /// <returns></returns>
        public int FetchVirtualMemory(uint virtualAddress, PageTable pt)
        {

#if ENABLE_BREAKPOINTS
            if (IsBreakpoint(virtualAddress, BreakpointType.VirtualMemoryRead))
            {
                Logger.Dbg($"Virtual Memory READ (FETCH) breakpoint at {Numeric.Num2Str(virtualAddress)}  PC={Numeric.Num2Str(regs.PC)}");
                Debugger.hitBreakpoint = true;
            }
#endif
            int pa = mapVirtualToPhysical(virtualAddress, AccessMode.FETCH, pt);
            if (pa == -1)
            {
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return 0x00; // In case we hade a Memory Protection but it wasn't caught => Memory Management disabled
            }


            return ReadPhysicalMemory((uint)pa);
        }


        /// <summary>
        /// Write to ND Memory
        /// </summary>
        /// <param name="virtualAddress"></param>
        /// <param name="value">16 bit value</param>
        /// <param name="pt">Standard page table or alternate page table</param>
        /// <param name="wm">MSB, LSB or the whole WORD (16 bit value)</param>
        public void WriteVirtualMemory(uint virtualAddress, ushort value, PageTable pt, WriteMode wm = WriteMode.WORD)
        {
#if ENABLE_BREAKPOINTS
            if (IsBreakpoint(virtualAddress, BreakpointType.VirtualMemoryWrite))
            {
                Logger.Dbg($"Virtual Memory WRITE breakpoint at {Numeric.Num2Str(virtualAddress)}  PC={Numeric.Num2Str(regs.PC)}");
                Debugger.hitBreakpoint = true;
            }
#endif

            // DIAGNOSTIC: LOGICAL-address write watch (see DiagLogWatchAddr in CpuND100.cs).
            //
            // The physical watch (DiagMemWatchAddr) cannot answer "who writes THIS cell" when the
            // cell is named by a LOGICAL address, and at PIL=1 that is the only way it can be
            // named: background levels use their own page tables, so the same logical word is a
            // different physical word from one moment to the next.
            //
            // WHY (2026-09-07, B12): the check that rejects LED's MON 50B is
            //   066064 LDA ,B -44 ; 066065 JAZ -> the 153B stub
            // with B=0o176200 at the failure, i.e. logical cell 0o176134. Knowing whether ANYTHING
            // writes that cell - and from where - is the difference between "a field SINTRAN never
            // fills" and "a field something clears". One compare per write when disarmed.
            if ((virtualAddress == DiagLogWatchAddr || virtualAddress == DiagLogWatchAddr2)
                && (DiagLogWatchPil < 0 || regs.PIL == DiagLogWatchPil))
            {
                DiagLogWatchHits++;

                // The VALUE filter runs before the row budget is spent - see DiagLogWatchValue
                // for why (a first-N cap filled entirely with boot-clear zero-writes hid the
                // one write a 35-minute run was mounted to catch). HITS still counts every
                // write, so the denominator stays honest and a filtered row is never silent
                // about how much it dropped.
                bool valueWanted = DiagLogWatchValue == -1
                    || (DiagLogWatchValue == -2 ? (ushort)value != 0 : (ushort)value == (ushort)DiagLogWatchValue);
                if (valueWanted && DiagLogWatchLog.Count < DiagLogWatchMax)
                {
                    // PA of the WRITING PC, for the same reason the path trace carries one: a
                    // logical PC on a background level cannot be named, and PA == VA is what tells
                    // you the code is RESIDENT (and therefore readable in
                    // resident/SINTRAN-DATA_commoncode.dis) rather than paged.
                    //
                    // MEASURED 2026-09-07: without it, two of three writers of the cell behind B12
                    // resolved cleanly in the resident disassembly (a MOVEW block copy and an
                    // STA ,X 0 fill loop) while the third landed on a run of zero words - i.e. it
                    // is NOT resident, and there was no way to tell that from the row.
                    //
                    // NOTE the PC recorded here is POST-fetch, so the storing instruction is the
                    // word BEFORE it. That is not corrected in the row on purpose - correcting it
                    // silently would make the row disagree with every other probe.
                    DiagLogWatchLog.Add(
                        // The ND-100 MON-trail counter (SintranLayer.AllMonCount) so these rows can be
                        // ordered against the [MONALL] entries in one timeline. [2026-09-09]
                        $"logw #mon{(sintran != null ? sintran.AllMonCount : -1)} @0o{System.Convert.ToString((int)virtualAddress, 8)}"
                        // THE WATCHED CELL'S OWN PHYSICAL ADDRESS.
                        //
                        // This watch matches a LOGICAL address, and every interrupt level has
                        // its own page table - so without this column, writes to MANY DIFFERENT
                        // physical cells that merely share one logical address are counted as
                        // writes to "the same cell". MEASURED 2026-09-07: watching 0o176134 with
                        // pil=-1 reported 4985 hits and led to the conclusion "this is busy
                        // shared memory", which may be an artifact of exactly that conflation.
                        // Grouping the rows by cellPA is what separates one real cell from many.
                        + $" cellPA={(DiagTranslateDataSafe(virtualAddress, pt) is int _cpa && _cpa >= 0 ? "0o" + System.Convert.ToString(_cpa, 8) : "?")}[{pt}]"
                        + $" PC=0o{System.Convert.ToString(regs.PC, 8)}"
                        + $" pcPA={(DiagTranslatePcSafe((ushort)regs.PC) is int _wpa && _wpa >= 0 ? "0o" + System.Convert.ToString(_wpa, 8) : "?")}"
                        // THE EXECUTING OPCODE. Without it the writer cannot be identified at all
                        // when its code is PAGED: a logical PC on a background level maps to a
                        // DIFFERENT physical word from moment to moment, so re-triggering a path
                        // trace on that same PC catches other code entirely (MEASURED: 22,564
                        // triggers at 0o34405, PA=0o1460405, while the write happened at
                        // PA=0o366406). The opcode is captured at the instant of the write, so it
                        // identifies the instruction even though the address does not - and a
                        // segment can then be matched by CONTENT rather than by address.
                        + $" OP=0o{System.Convert.ToString(regs.fetched != null ? ((FetchedInstruction)regs.fetched).OpCode : 0, 8)}"
                        + $" PIL={regs.PIL}"
                        // L and X name the CALLER and the BASE. Measured 2026-09-07: the writer
                        // that wipes the B12 field is a GENERIC 1024-word clear (X walks
                        // 0o166000..0o170000 in the captured pass) called with different bases, so
                        // the instruction alone says nothing about which buffer is being cleared.
                        // L is the return address of whoever called it and X is the base actually
                        // being zeroed - together they identify the pass, which the opcode cannot.
                        + $" L=0o{System.Convert.ToString((ushort)regs.currentRegisters.L, 8)}"
                        + $" X=0o{System.Convert.ToString((ushort)regs.currentRegisters.X, 8)}"
                        // A, D and T as well: for a MOVEW writer (op 143101/143103) A and D are the
                        // source and destination blocks and X the count, and only those say WHICH
                        // string was copied over the cell. [2026-09-09, NC-A06 UECOM]
                        + $" A=0o{System.Convert.ToString((ushort)regs.currentRegisters.A, 8)}"
                        + $" D=0o{System.Convert.ToString((ushort)regs.currentRegisters.D, 8)}"
                        + $" T=0o{System.Convert.ToString((ushort)regs.currentRegisters.T, 8)}"
                        + $" new=0o{System.Convert.ToString(value, 8)}");
                }
            }

            // DIAGNOSTIC: VALUE FIND - "where does this number come from", for ANY address.
            //
            // The watches above all need the CELL named up front. That is the wrong way round for
            // a value that travels: chasing the failing segment STATE 0o167010 took one watch to
            // find the store, a PC watch to recover B, and a third watch on the frame slot - and
            // the slot turned out to be a generic register save written 101638 times, so it only
            // gave an answer because the value filter could pick 8 rows out of it. A value-first
            // search asks the question directly and needs no address at all.
            //
            // One compare per write when disarmed, same cost as the watches above.
            if (DiagValFindValue >= 0 && (ushort)value == (ushort)DiagValFindValue)
            {
                DiagValFindHits++;
                if (DiagValFindLog.Count < DiagValFindMax)
                {
                    var vf = regs.currentRegisters;
                    DiagValFindLog.Add(
                        // PC is POST-fetch here, exactly as in the logical watch above, so the
                        // storing instruction is the word BEFORE it. Left uncorrected on purpose
                        // so the rows agree with every other probe in this file.
                        // The ND-100 MON-trail counter, same as the logw rows, so a value-find row
                        // can be placed against the [MONALL] trail and the call it happened in named.
                        // Added 2026-09-23 while hunting who writes the ND-500 install word 0xEB28.
                        $"valfind #mon{(sintran != null ? sintran.AllMonCount : -1)} @0o{System.Convert.ToString((int)virtualAddress, 8)}"
                        + $" PC=0o{System.Convert.ToString(regs.PC, 8)} PIL={regs.PIL}"
                        + $" A=0o{System.Convert.ToString((ushort)vf.A, 8)}"
                        + $" D=0o{System.Convert.ToString((ushort)vf.D, 8)}"
                        + $" T=0o{System.Convert.ToString((ushort)vf.T, 8)}"
                        + $" X=0o{System.Convert.ToString((ushort)vf.X, 8)}"
                        + $" B=0o{System.Convert.ToString((ushort)vf.B, 8)}"
                        + $" L=0o{System.Convert.ToString((ushort)vf.L, 8)}"
                        // The instruction count, so a VALFIND row can be ORDERED against an entry
                        // watch or another VALFIND row. Without it two writes in the same MON call
                        // cannot be put in sequence, and "A happens before B" stays a reading of how
                        // close their addresses look. Added 2026-09-24 to order the fill of the
                        // 0o177401 table against the scan that reads it.
                        + $" @instr {DiagTotalInstructions}");
                }
            }

            int pa = mapVirtualToPhysical(virtualAddress, AccessMode.WRITE, pt);
            if (pa == -1)
            {
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return; // In case we hade a Memory Protection but it wasn't  caught => Memory Management disabled
            }

#if ENABLE_BREAKPOINTS
            if (IsBreakpoint((uint)pa, BreakpointType.MemoryWrite))
            {
                Logger.Dbg($"Memory WRITE breakpoint at {Numeric.Num2Str(pa)}  PC={Numeric.Num2Str(regs.PC)}");
                Debugger.hitBreakpoint = true;
            }
#endif
            ushort org = 0;
            switch (wm)
            {
                case WriteMode.MSB: // Bits 15-8
                    org = (ushort)ReadPhysicalMemory((uint)pa);
                    org = (ushort)((org & 0xFF) | ((value & 0xFF) << 8));
                    break;

                case WriteMode.LSB: // Bits 7-0
                    org = (ushort)ReadPhysicalMemory((uint)pa);
                    org = (ushort)((org & 0xFF00) | (value & 0xFF));
                    break;

                case WriteMode.WORD:
                    org = value;
                    break;
            }

            WritePhysicalMemory((uint)pa, org);

        }

        /// <summary>
        /// Read word from memory - Physical, no virtual mapping
        /// </summary>
        /// <param name="physicalAddress"></param>
        /// <param name="value"></param>
        /// <param name="privileged">True if called from privileged instruction. Will give access to ShadowMemory if address is in range</param>
        /// <returns></returns>
        public int ReadPhysicalMemory(uint physicalAddress, bool privileged = false)
        {

            if (SystemBus == null) return 0;

            physicalAddress = physicalAddress & ((1 << 24) - 1); // limit address to max 24 bits

            // Check ECCR and trigger interrupt if needed (only for local RAM)
            CheckECCR(physicalAddress, AccessMode.READ);

            if (IsAddressShadowMemory(physicalAddress, privileged))
            {
                return regs.pagingTables.Read(physicalAddress, regs.SEXI);
            }

#if ENABLE_BREAKPOINTS
            if (IsBreakpoint(physicalAddress, BreakpointType.MemoryRead))
            {
                Logger.Dbg($"Memory READ breakpoint at {Numeric.Num2Str(physicalAddress)}  PC={Numeric.Num2Str(regs.PC)}");
                Debugger.hitBreakpoint = true;
            }
#endif

            bool outOfRange = false;
            if ((physicalAddress > MAX_MEMORY) || (physicalAddress < 0))
                outOfRange = true;

            if (!outOfRange)
            {
                try
                {
                    int rvValue = SystemBus.ReadMemory16(physicalAddress << 1); // Underlying memory object uses bytes. ND Memory is 16-bits wide so we need to compensate for that with *2 or <<1
                    // OPT-IN OFT file-type watch (see CpuND100.OftWatch.cs). One bool test when
                    // disarmed; records the READ value only when the address is in the window.
                    if (_oftWatch) Nd100OftWatchNote(false, physicalAddress, (ushort)rvValue);
                    return rvValue;
                }
                catch (Exception)
                {
                    outOfRange = true;
                }
            }

            if (outOfRange)
            {
                HandleMemoryOutOfRange(physicalAddress);

            }
            return 0x00;
        }



        /// <summary>
        /// Write word to memory - Physical, no virtual mapping
        /// </summary>
        /// <param name="physicalAddress"></param>
        /// <param name="value"></param>
        /// <param name="privileged">True if called from privileged instruction. Will give access to ShadowMemory if address is in range</param>
        /// <summary>
        /// Non-zero while the ND-100 CPU is performing a store through this path.
        /// </summary>
        /// <remarks>
        /// WHY [2026-09-23]: a memory trace could see that a write was NOT an ND-500 Port B
        /// access and NOT a device DMA, and still not know it was the CPU - "not the two things
        /// I can detect" is not a proof. Marking the CPU's own store path makes the positive
        /// claim available, so a trace can say `nd100-cpu` where it is true and keep
        /// `unattributed` for writes it genuinely cannot place. Same shape as
        /// <c>CpuND500.Nd500PortBDepth</c> and <c>NDBusDeviceBase.DeviceDmaDepth</c>.
        /// </remarks>
        public static int Nd100CpuStoreDepth;

        public void WritePhysicalMemory(uint physicalAddress, ushort value, bool privileged = false)
        {

            if (SystemBus == null) return;

            physicalAddress = physicalAddress & ((1 << 24) - 1); // max 24 bits

            // DIAGNOSTIC (see DiagMemWatchAddr in CpuND100.cs): record guest PC + PIL for every
            // write to the one watched physical word. One compare when disarmed (0xFFFFFFFF
            // matches no masked 24-bit address), so the hot path stays flat.
            if (physicalAddress == DiagMemWatchAddr)
            {
                DiagMemWatchHits++;
                if (DiagMemWatchLog.Count < DiagMemWatchMax)
                {
                    int oldVal = ReadPhysicalMemory(physicalAddress, privileged);
                    DiagMemWatchLog.Add(
                        $"memw @0o{System.Convert.ToString(physicalAddress, 8)} PC=0o{System.Convert.ToString(regs.PC, 8)} PIL={regs.PIL} old=0o{System.Convert.ToString(oldVal, 8)} new=0o{System.Convert.ToString(value, 8)}");
                }
            }

            // OPT-IN OFT file-type watch (see CpuND100.OftWatch.cs). One bool test when disarmed;
            // records the WRITE value only when the address is in the window. Placed before the
            // shadow-memory branch so a write aimed at the watched word is always seen, whatever
            // memory it lands in.
            if (_oftWatch) Nd100OftWatchNote(true, physicalAddress, value);

            // Check ECCR and trigger interrupt if needed (only for local RAM)
            CheckECCR(physicalAddress, AccessMode.WRITE);

            if (IsAddressShadowMemory(physicalAddress, privileged))
            {
                // Opt-in B26 diagnostic: record who built this page-table word (inert unless
                // the ND100_PT_TRACE environment variable is set - see Nd100PageTableTrace.cs).
                if (Nd100PageTableTrace.Enabled)
                    Nd100PageTableTrace.ShadowWrite(physicalAddress, value, (ushort)regs.PC, regs.PIL);

                regs.pagingTables.Write(physicalAddress, value, regs.SEXI);
                return;
            }


#if ENABLE_BREAKPOINTS
            if (IsBreakpoint(physicalAddress, BreakpointType.MemoryWrite))
            {
                Logger.Dbg($"Memory WRITE breakpoint at {Numeric.Num2Str(physicalAddress)}  PC={Numeric.Num2Str(regs.PC)}");
                Debugger.hitBreakpoint = true;
            }
#endif
            bool outOfRange = false;


            if ((physicalAddress > MAX_MEMORY) || (physicalAddress < 0))
                outOfRange = true;

            if (!outOfRange)
            {
                // Mark the store so a memory trace can name the ND-100 CPU as the writer instead
                // of leaving the row unattributed - see Nd100CpuStoreDepth above.
                Nd100CpuStoreDepth++;
                try
                {
                    SystemBus.WriteMemory16(physicalAddress << 1, value);
                }
                catch (Exception)
                {
                    outOfRange = true;
                }
                finally { Nd100CpuStoreDepth--; }
            }

            if (outOfRange)
            {
                HandleMemoryOutOfRange(physicalAddress);
            }
        }


        void HandleMemoryOutOfRange(uint physicalAddress)
        {

            ushort PEA = (ushort)(physicalAddress & 0xFFFF); // Lower 16 bits of physical memory
            ushort PES = (ushort)(physicalAddress >> 16 & 0xFF); // Upper 8 bits of physical memory

            // Set and LOCK regs
            regs.SetPEA(PEA); //  set 16 least significant address bits
            regs.SetPES(PES);

            InternalInterruptLvl14(InternalInterrupt.MEMORY_OUT_OF_RANGE, regs.PC, physicalAddress); // Level 9-MOR Memory out of range
        }


        /// <summary>
        /// Check if we are allowed to run a privileged instruction
        /// 
        /// Privileged intructions are only available to programs running in system mode (rings 2 and 3) or when memory protection is disabled;
        /// </summary>
        /// <returns>TRUE if allowed to execute</returns>
        bool CheckPriv()
        {
            if (regs.PONI == false) return true; // memory protection disabled

            // Check ring
            ushort pcr = regs.PCR[regs.PIL];
            byte ring = (byte)(pcr & 0x03);

            if ((ring == 2) || (ring == 3)) return true;

            // Failed, not allowed to execute
            return false;
        }
    }


    internal class CPUException : Exception
    {

        public string Description { get; set; }
        public uint VectorAddress;
        public uint MemoryAddress;
        public string SourceDescription;

        public CPUException(string description, uint vectorAddress, uint memoryAddress, string source = "")
        {
            Description = description;
            VectorAddress = vectorAddress;
            MemoryAddress = memoryAddress;
            SourceDescription = source;
        }
    }

}
