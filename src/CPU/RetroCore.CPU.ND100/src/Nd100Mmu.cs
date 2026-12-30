//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define _DEGRADE_ // Enable ring-down trap

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Common;
using static RetroCore.CPU.ND100.CpuND100;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// The ND-100 memory management system (paging) as the plug-in part every CPU with paging has
    /// in this repository: it turns a 16-bit virtual address into a physical word address and
    /// says so when the access is not allowed.
    /// </summary>
    /// <remarks>
    /// <para>The mapping is the body of <c>CpuND100.mapVirtualToPhysical</c> and
    /// <c>checkPageProtection</c> as they were in <c>CpuND100.MMS.cs</c>, moved here with their
    /// comments. Two things are different, because the rules for a paging part here ask for them:</para>
    /// <list type="bullet">
    ///   <item><description><b>It never throws.</b> The old mapping set the paging status register
    ///   and raised the internal interrupt (by throwing) from inside. Here a fault is returned,
    ///   with which page table, which page and which physical address it was
    ///   (<see cref="FaultPageTable"/>, <see cref="FaultVpn"/>, <see cref="FaultPhysicalAddress"/>),
    ///   and <c>CpuND100.mapVirtualToPhysical</c> sets the register and raises the interrupt, in the
    ///   same order as before.</description></item>
    ///   <item><description><b>There is a call that changes nothing</b>
    ///   (<see cref="TranslateAtContext"/>, <see cref="TestAddress"/>) for the debugger: no "page
    ///   used" or "written" mark, no lowering of the ring, no log line.</description></item>
    /// </list>
    /// <para><b>The side value</b> of an access carries what the ND-100 mapping needs beyond
    /// read / write / fetch: bit 0 is set for the alternative page table, and bits 1 to 3 hold the
    /// ND-100 access mode flags (<see cref="AccessMode"/>: READ, WRITE, FETCH), so the indirect
    /// read (READ and FETCH together) is not lost. <see cref="Side"/> builds it. A side value with
    /// no access mode bits takes the mode from the access kind.</para>
    /// <para><b>The context</b> of the cold calls is the interrupt level (0 to 15), whose paging
    /// control register picks the page table; -1 is the current level.</para>
    /// <para><b>The space</b> is always 0: both page tables of the ND-100 lead to the same
    /// physical memory.</para>
    /// <para>The physical address is a WORD address, as everywhere in the ND-100 CPU; the bus is
    /// byte addressed, so the CPU's physical read and write shift it left by one.</para>
    /// <para>The page tables are not in memory on the bus: they are in the registers object
    /// (<c>Registers.pagingTables</c>) and seen at the top addresses by ring 3 ("shadow memory").
    /// Nothing is cached here, so <see cref="Flush"/> has nothing to drop.</para>
    /// </remarks>
    public sealed class Nd100Mmu : IAddressTranslator
    {
        /// <summary>Side value bit 0: the access uses the alternative page table.</summary>
        public const int SideAlternativePageTable = 1;

        /// <summary>How far the ND-100 access mode flags are shifted up in the side value.</summary>
        public const int SideAccessModeShift = 1;

        private readonly CpuND100 _cpu;
        private readonly Registers regs;

        /// <summary>The page table of the last fault.</summary>
        public uint FaultPageTable { get; private set; }

        /// <summary>The virtual page number (upper 6 bits of the address) of the last fault.</summary>
        public uint FaultVpn { get; private set; }

        /// <summary>The page table entry of the last fault, for the log line.</summary>
        public uint FaultPageTableEntry { get; private set; }

        /// <summary>The ring of the level at the last fault, for the log line.</summary>
        public byte FaultRing { get; private set; }

        /// <summary>The ring of the page at the last fault, for the log line.</summary>
        public byte FaultPageTableRing { get; private set; }

        /// <summary>The physical word address of the last "memory out of range" fault.</summary>
        public uint FaultPhysicalAddress { get; private set; }

        /// <inheritdoc/>
        public event MemoryAccessedHandler? VirtualMemoryAccessed;

        /// <summary>Makes the paging part of one ND-100 CPU.</summary>
        /// <param name="cpu">The CPU it belongs to (paging type, physical bus).</param>
        /// <param name="regs">The CPU's registers (paging control registers, page tables, status bits).</param>
        public Nd100Mmu(CpuND100 cpu, Registers regs)
        {
            _cpu = cpu;
            this.regs = regs;
        }

        /// <summary>Builds the side value of an access.</summary>
        /// <param name="am">The ND-100 access mode.</param>
        /// <param name="pt">Standard or alternative page table.</param>
        /// <returns>The side value for <see cref="Translate"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Side(AccessMode am, PageTable pt)
        {
            return ((int)am << SideAccessModeShift) | (pt == PageTable.AlternativePageTable ? SideAlternativePageTable : 0);
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            space = 0;
            return Map(virtualAddr, kind, sideChannel, regs.PIL, true, out physicalAddr, out fault);
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            space = 0;
            int level = contextOverride < 0 ? regs.PIL : (contextOverride & 0xF);
            return Map(virtualAddr, kind, sideChannel, level, false, out physicalAddr, out fault);
        }

        /// <inheritdoc/>
        public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            space = 0;
            return Map(virtualAddr, kind, sideChannel, regs.PIL, false, out physicalAddr, out fault);
        }

        /// <summary>Nothing is cached, so there is nothing to drop.</summary>
        /// <param name="scope">Not used.</param>
        /// <param name="context">Not used.</param>
        /// <param name="virtualAddr">Not used.</param>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
        }

        /// <summary>
        /// Forgets the details of the last fault. The paging state itself (control registers, page
        /// tables, status register) is in the registers object and is reset there.
        /// </summary>
        public void Reset()
        {
            FaultPageTable = 0;
            FaultVpn = 0;
            FaultPageTableEntry = 0;
            FaultRing = 0;
            FaultPageTableRing = 0;
            FaultPhysicalAddress = 0;
        }

        /// <summary>
        /// Tells the listeners (the debugger's watch points) about one access by virtual address.
        /// Called by the CPU's virtual read and write, which know the value.
        /// </summary>
        /// <param name="address">The virtual address.</param>
        /// <param name="value">The byte read or written.</param>
        /// <param name="isWrite">True for a write.</param>
        /// <param name="accessType">What kind of access it was.</param>
        internal void RaiseVirtualMemoryAccessed(uint address, byte value, bool isWrite, MemoryAccessType accessType)
        {
            VirtualMemoryAccessed?.Invoke(address, 0, value, isWrite, "ND-100 virtual", accessType);
        }

        /// <summary>True when somebody listens to <see cref="VirtualMemoryAccessed"/>.</summary>
        internal bool HasVirtualMemoryListeners => VirtualMemoryAccessed != null;

        // The layout of the shadow memory (where ring 3 sees the page tables) is described in
        // CpuND100.MMS.cs, above CpuND100.IsAddressShadowMemory, which calls the method below.

        /// <summary>
        /// Check if PageTables are in ShadowMemory
        /// </summary>
        /// <param name="addr"></param>
        /// <param name="pcr">The paging control register of the level that asks.</param>
        /// <param name="privileged">True if called from a privileged instruction, which reaches ShadowMemory on every ring.</param>
        /// <returns></returns>
        internal bool IsAddressShadowMemory(uint addr, ushort pcr, bool privileged)
        {
            int ring = pcr & 0x03;
            bool mms2Enabled = ((pcr & 1 << 2) != 0); // Is MMS-2 with 16-page-tables enabled on this PCR level ?

            if ((ring == 3) || (regs.PONI == false) || privileged)
            {
                if (regs.SEXI == true)
                {
                    if ((_cpu.mmsType == MMSType.MMS2) && mms2Enabled)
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
        /// Map a 16 bit virtual address to a 16, 19 or 24 bit physical address depending on configuration.
        /// Also does memory protection
        /// </summary>
        /// <param name="virtualAddress">A 6 bit virtual address</param>
        /// <param name="kind">Read, write or instruction fetch; used when the side value holds no access mode.</param>
        /// <param name="sideChannel">Selects adress mapping (bit 0) and holds the ND-100 access mode (see <see cref="Side"/>).</param>
        /// <param name="level">The interrupt level whose paging control register is used.</param>
        /// <param name="live">
        /// True for an access of the running CPU: the ring is lowered where the hardware lowers it and
        /// the page is marked used / written. False for a look that must change nothing.
        /// </param>
        /// <param name="physicalAddress">Up to 24-bit phyical address.</param>
        /// <param name="fault">What stopped the access, when the result is false.</param>
        /// <returns>True when the address was mapped.</returns>
        private bool Map(uint virtualAddress, AccessKind kind, int sideChannel, int level, bool live,
            out uint physicalAddress, out TranslationFault fault)
        {
            fault = TranslationFault.None;

            PageTable pt = (sideChannel & SideAlternativePageTable) != 0 ? PageTable.AlternativePageTable : PageTable.StandardPageTable;
            AccessMode am = (AccessMode)(sideChannel >> SideAccessModeShift);
            if (am == 0)
            {
                am = kind == AccessKind.Write ? AccessMode.WRITE
                    : (kind == AccessKind.InstructionFetch ? AccessMode.FETCH : AccessMode.READ);
            }

            virtualAddress = virtualAddress & 0xFFFF; // Make sure its no more than 16-bits
            byte pageTable = 0;

            // Read PCR for the current level and calculate the ring we are executing the code under.
            ushort pcr = regs.PCR[level]; // Read out the Page Control Register for the current level
            byte ring = (byte)(pcr & 0x03);  // 2 lower bits of the PCR is the Ring the current level is using


            // Ring 3 is the most powerfull, and for Ring 3 RAM will always be in the shadow of PageTable RAM
            if ((ring == 3) && (IsAddressShadowMemory(virtualAddress, pcr, false)))
            {
                physicalAddress = virtualAddress; // Read/WritePhysical will handle the actual access to shadow memory
                return true;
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
            {
                physicalAddress = virtualAddress & 0xFFFF;
                return true;
            }


            // Calculate VPN and DIP
            uint DIP = virtualAddress & 0x3FF; // lower 10 bites - Displacement
            uint VPN = (virtualAddress >> 10) & 0x3f; // upper 6 bits - Virtual Page number

            PageTableMode ptm = PageTableMode.Four; // Default to four pagetables



            // Find PageTable Number and identify if we have the optional 16 page-table mode
            if ((regs.currentRegisters.STS.PTM) && (pt == PageTable.AlternativePageTable))
            {
                if ((pcr & 1 << 2) != 0 && (_cpu.mmsType == MMSType.MMS2))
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
                if ((pcr & 1 << 2) != 0 && (_cpu.mmsType == MMSType.MMS2))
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

            byte pageTableRing = (byte)((pageTableEntry >> 25) & 0x03);

            FaultPageTable = pageTable;
            FaultVpn = VPN;
            FaultPageTableEntry = pageTableEntry;
            FaultRing = ring;
            FaultPageTableRing = pageTableRing;

            // Check for page protection
            fault = checkPageProtection(pageTableEntry, am);
            if (fault != TranslationFault.None)
            {
                // We should never get here, but added a return statement anyway! (Will end up here if interrupts are disabled?)
                physicalAddress = 0;
                return false;
            }


            //if ((pageTableRing != ring) && (am == AccessMode.FETCH))
            //	Debug.WriteLine("woot");

            // Degrade ?
            // If a program in ring 3 executes instructions assigned to rings 0,1 or 2, its ring number is reduced accordingly.
            // Such accessess are detected by hardware which automatically changes the ring number in the PCR register for the current program level.
            // NB! This degrading only occurs when lower ring instruction codes are executed, but not when data is accessed
#if _DEGRADE_
            if ((am.HasFlag(AccessMode.FETCH)) && (pageTableRing < ring) && (ring == 3)) // ?? => && (regs.PIL!=0))
            {
                if (live)
                {
                    if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                        Logger.Log($"[{regs.PIL}] Ring Downgrade Trap. From  Ring={ring} to PT-Ring={pageTableRing} Accessmode ={am} PGS={Numeric.Num2Str(regs.PGS)} PageTable={pageTable} VPN={VPN} PageTableEntry=0x{pageTableEntry:X8}", Logger.LogLevel.CPU);
                }

                // Degrade!
                ring = pageTableRing;

                if (live)
                {
                    regs.PCR[level] = (ushort)(regs.PCR[level] & 0xFFFC); // Clear ring bits in PCR		
                    regs.PCR[level] = (ushort)(regs.PCR[level] | ring); // Set bit 0-1 in PCR to the current ring level
                }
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
                FaultRing = ring;

                // We should never get here, but added a return statement anyway! (Will end up here if interrupts are disabled?)
                physicalAddress = 0;
                fault = TranslationFault.SupervisorViolation;
                return false;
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
            physicalAddress = (uint)((PPN << 10) | DIP);

            bool outOfRange = false;


            if (physicalAddress > _cpu.MAX_MEMORY)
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
                //
                // In this repository the question is asked of the ND-100's card crate, which the
                // machine plugs into the CPU (CpuND100.PhysicalMemory): a card that carries memory
                // of its own is asked before main memory, and the bus's own test does not know
                // that. A CPU without one (a test that gives it a plain bus) takes memory as
                // present, which is what the old bus interface answered when a bus had no mapping
                // table.
                INd100PhysicalMemory? physicalMemory = _cpu.PhysicalMemory;
                if (physicalMemory != null && !physicalMemory.IsAddressMapped((uint)(physicalAddress << 1)))
                    outOfRange = true;
            }

            if (outOfRange)
            {
                FaultRing = ring;
                FaultPhysicalAddress = physicalAddress;

                // We should never get here, but added a return statement anyway! (Will end up here if interrupts are disabled?)
                fault = TranslationFault.BusError;
                return false;
            }
            else if (live)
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
            return true;
        }

        /// <summary>
        /// Check if we have access to memory. A faulty access is answered with the fault; the CPU
        /// raises the internal interrupt for it.
        /// </summary>
        /// <param name="pageTableEntry"></param>
        /// <param name="am"></param>
        /// <returns>
        /// <see cref="TranslationFault.None"/> when the access is allowed;
        /// <see cref="TranslationFault.PageFault"/> when the page is not in memory;
        /// <see cref="TranslationFault.ProtectionError"/> when the page is there but this kind of
        /// access is not permitted.
        /// </returns>
        private static TranslationFault checkPageProtection(ulong pageTableEntry, AccessMode am)
        {
            ulong accessBits = 0;
            ulong pfMask = 7L << 29;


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


            // Page 89 (Chapter 3) in ND-110 Functional Description
            // If the combination of WPM, RPM and FPM are all zero, this is interpreted as page not in memory and will generate an internal interrupt as page fault
            if ((pageTableEntry & pfMask) == 0)
            {
                // Ends up here if Interrupt is not caught.
                return TranslationFault.PageFault;
            }

            // Check is accessbit (or bits) is set, if so the AND will return a none zero value. A zero means no acccess
            if ((pageTableEntry & accessBits) == 0)
            {
                // Ends up here if Interrupt is not caught.
                return TranslationFault.ProtectionError;
            }

            // No errors :-)
            return TranslationFault.None;
        }
    }
}
