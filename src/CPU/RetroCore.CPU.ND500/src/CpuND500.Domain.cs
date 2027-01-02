//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// ND-500 Domain System Implementation
    ///
    /// Implements cross-domain calling mechanism for memory protection and privilege separation.
    /// Domains provide isolation between kernel (Domain 0) and user programs (Domain 1-255).
    ///
    /// Key Concepts:
    /// - CAD (Current Active Domain): Which domain is currently executing
    /// - DIT (Domain Information Table): Per-domain state storage (TOS, LL, HL, THA)
    /// - Domain Boundary: Marked by PREVB=0, RETA=0 in stack frame
    /// - Cross-domain calls: Only via ENTM instruction
    /// - Memory Protection: LL register enforced on all accesses
    ///
    /// Reference: RetroCore/Emulated.HW/ND/CPU/ND500/spec/DOMAIN_CHANGE_IMPLEMENTATION.md
    /// </summary>
    public partial class CpuND500
    {
        // ═══════════════════════════════════════════════════════
        // DOMAIN CONSTANTS
        // ═══════════════════════════════════════════════════════

        // ───────────────────────────────────────────────────────
        // DOMAIN INFORMATION TABLE (Process Control Block) LAYOUT
        //
        // CORRECTED 2026-07-30. The previous layout - 16 bytes per domain with
        // TOS/LL/HL/THA at 0/4/8/12 - was invented and does not exist on the
        // hardware. With a 16-byte stride every domain's entry overlapped the
        // next, and the table carried none of the trap-control fields, so
        // trap enables and mother-domain dispatch could not be modelled at all.
        //
        // These offsets are read from the authoritative NDIX kernel header
        // machine/pcb.h (id "3.7 88/11/29"), struct pcb:
        //     short pcb_pc[MAXSEG];   Program Capabilities
        //     short pcb_dc[MAXSEG];   Data Capabilities
        //     struct pcb_call;        Domain Call Information
        //     struct pcb_trap;        Trap Handling Information
        //     long  pcb_ote1, pcb_ote2;    Own Trap Enable
        //     long  pcb_cte1, pcb_cte2;    Child Trap Enable
        //     long  pcb_mte1, pcb_mte2;    Mother Trap Enable
        //     long  pcb_temm1, pcb_temm2;  Trap Enable Modification Mask
        //     caddr_t pcb_tha;        Trap Handler Address
        //     char  pcb_md;           Mother Domain
        //     char  pcb_ith;          Inside Trap Handler flag
        //     long  pcb_tos, pcb_ll, pcb_hl;
        //     char  pcb_pia;          Privileged Instructions Allowed
        //     char  pcb_cad, pcb_ced;
        // and "#define PCBSIZ 256 /* Each PCB occupies 256 bytes */".
        //
        // Matches nd500x src/cpu/cpu.c (NDIX_DIT_STRIDE / DIT_OFF_*) field for
        // field, so both emulators read the same guest table.
        // ───────────────────────────────────────────────────────

        /// <summary>DIT entry size - PCBSIZ, 256 bytes per domain (pcb.h:147)</summary>
        private const int DIT_ENTRY_SIZE = 256;

        /// <summary>Trapping domain saved into the handler domain's entry (pcb_trap)</summary>
        private const int DIT_TRAPPED_OFFSET = 139;

        /// <summary>Trapping domain's alternative domain (pcb_trap)</summary>
        private const int DIT_TRAP_ALT_OFFSET = 140;

        /// <summary>Trapping domain's ST1 (pcb_trap)</summary>
        private const int DIT_TRAP_ST1_OFFSET = 142;

        /// <summary>Trapping domain's ST2 (pcb_trap)</summary>
        private const int DIT_TRAP_ST2_OFFSET = 146;

        /// <summary>Own Trap Enable, low 32 bits (pcb_ote1)</summary>
        private const int DIT_OTE1_OFFSET = 150;

        /// <summary>Own Trap Enable, high 32 bits (pcb_ote2)</summary>
        private const int DIT_OTE2_OFFSET = 154;

        /// <summary>Mother Trap Enable, low 32 bits (pcb_mte1)</summary>
        private const int DIT_CTE1_OFFSET = 158;

        /// <summary>pcb_cte2 - child trap enable, high half. Microcode LOADCT_CTE reads DPA+0x22.</summary>
        private const int DIT_CTE2_OFFSET = 162;

        /// <summary>pcb_mte1 - MOTHER trap enable, low half. Microcode LOADCT_MTE reads DPA+0x26.</summary>
        private const int DIT_MTE1_OFFSET = 166;

        /// <summary>Mother Trap Enable, high 32 bits (pcb_mte2)</summary>
        private const int DIT_MTE2_OFFSET = 170;

        /// <summary>Offset of THA in DIT entry (pcb_tha)</summary>
        private const int DIT_TEMM1_OFFSET = 174;

        /// <summary>pcb_temm2 - trap enable modification mask, high half. LOADCT_TEMM reads DPA+0x32.</summary>
        private const int DIT_TEMM2_OFFSET = 178;

        /// <summary>pcb_tha - trap handler address. Microcode LOADCT_THA reads DPA+0x36.</summary>
        private const int DIT_THA_OFFSET = 182;

        /// <summary>Mother Domain number (pcb_md)</summary>
        private const int DIT_MD_OFFSET = 186;

        /// <summary>Inside Trap Handler flag (pcb_ith)</summary>
        private const int DIT_ITH_OFFSET = 187;

        /// <summary>Offset of TOS in DIT entry (pcb_tos)</summary>
        private const int DIT_TOS_OFFSET = 188;

        /// <summary>Offset of LL in DIT entry (pcb_ll)</summary>
        private const int DIT_LL_OFFSET = 192;

        /// <summary>Offset of HL in DIT entry (pcb_hl)</summary>
        private const int DIT_HL_OFFSET = 196;

        /// <summary>Privileged Instructions Allowed, bit 0 (pcb_pia)</summary>
        private const int DIT_PIA_OFFSET = 200;

        /// <summary>Kernel domain number</summary>
        private const byte KERNEL_DOMAIN = 0;

        /// <summary>Maximum number of domains</summary>
        private const int MAX_DOMAINS = 256;

        // PCB (Process Control Block) Constants
        // Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 156-196

        /// <summary>PCB size per domain (256 bytes)</summary>
        private const int PCB_SIZE = 256;

        /// <summary>Offset of pcb_call structure in PCB (after 32 PC + 32 DC = 64 words = 128 bytes)</summary>
        private const int PCB_CALL_OFFSET = 128;

        /// <summary>Offset of pcb_call.call_ce (calling domain) in PCB</summary>
        private const int PCB_CALL_CE_OFFSET = PCB_CALL_OFFSET + 0;

        /// <summary>Offset of pcb_call.call_ca (alternative domain) in PCB</summary>
        private const int PCB_CALL_CA_OFFSET = PCB_CALL_OFFSET + 1;

        /// <summary>Offset of pcb_call.call_x (reserved) in PCB</summary>
        private const int PCB_CALL_X_OFFSET = PCB_CALL_OFFSET + 2;

        /// <summary>Offset of pcb_call.call_p (calling P register) in PCB</summary>
        private const int PCB_CALL_P_OFFSET = PCB_CALL_OFFSET + 3;

        /// <summary>Offset of pcb_call.call_b (calling B register) in PCB</summary>
        private const int PCB_CALL_B_OFFSET = PCB_CALL_OFFSET + 7;

        // ═══════════════════════════════════════════════════════
        // DOMAIN DETECTION
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Determine which domain an address belongs to
        ///
        /// This is a simplified implementation. In a real ND-500 system with full MMU,
        /// domains are determined by the PST (Physical Segment Table) and PCB capabilities.
        ///
        /// For now, we use address ranges:
        /// - Domain 0 (Kernel): 0x00000000 - 0x0FFFFFFF (256MB)
        /// - Domain 1-255 (User): Based on memory layout or configuration
        /// </summary>
        /// <param name="address">Virtual address to check</param>
        /// <returns>Domain number (0-255)</returns>
        private byte GetDomainFromAddress(uint address)
        {
            // Extract segment from address (bits 31-27)
            int segment = (int)((address >> 27) & 0x1F);

            // If MMU is enabled, check PCB capabilities
            if ((programMMUEnabled || dataMMUEnabled) && PCBTable != null)
            {
                // Use current domain's PCB to map segment to PSN
                byte currentDomain = (byte)regs.CAD;
                if (currentDomain < MAXDOM)
                {
                    ProcessControlBlock pcb = PCBTable[currentDomain];
                    ushort programCap = pcb.ProgramCapabilities[segment];

                    // Check if this is an indirect segment (inter-domain call)
                    if ((programCap & PC_TYP) == PC_IND)
                    {
                        // Extract target domain from capability
                        int targetDomain = (programCap & PC_DOM) >> 5;
                        return (byte)(targetDomain & 0xFF);
                    }
                }
            }

            // Fallback: Simple address-based detection
            // Domain 0 (kernel) = first 256MB
            // Domain 1+ = higher addresses
            if (address < 0x10000000)
                return KERNEL_DOMAIN;
            else
                return (byte)((address >> 28) & 0xFF); // Use upper bits for domain
        }

        /// <summary>
        /// Check if an address represents a cross-domain call
        /// </summary>
        /// <param name="targetAddress">Target address being called</param>
        /// <returns>True if target is in different domain</returns>
        private bool IsCrossDomainCall(uint targetAddress)
        {
            byte targetDomain = GetDomainFromAddress(targetAddress);
            return targetDomain != regs.CAD;
        }

        // ═══════════════════════════════════════════════════════
        // DOMAIN INFORMATION TABLE (DIT) ACCESS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Read a 32-bit value from an ND-500 PHYSICAL address (big-endian).
        /// </summary>
        /// <param name="address">ND-500 physical byte address.</param>
        /// <returns>The 32-bit value at that address.</returns>
        /// <remarks>
        /// <para><b>Physical, not system bus - and the difference is not cosmetic</b></para>
        /// Every caller in this file is reading or writing the domain information table, which is
        /// at an ND-500 PHYSICAL address. <see cref="ReadPhysical32"/> routes such an address into
        /// the MPM window when one is attached and falls through to the system bus when it is not,
        /// so this is behaviour-identical wherever there is no MPM (the standalone loader and the
        /// NDIX setups) and correct where there is.
        /// <para>
        /// Measured, standoff 271: on the octobus lane the domain's table sits at ND-500 physical
        /// 0x000D9000 inside the MPM. A direct <c>ReadPhysical32</c> of 0x000D90BC returns
        /// <c>TOS=0x00000400</c>; the bare system-bus read at the same address returned 0, so
        /// every DIT field loaded as zero and the domain ran with no stack ceiling and no trap
        /// handler. Right offsets, wrong address space - the third time today that exact shape has
        /// produced a confident zero.
        /// </para>
        /// </remarks>
        private uint ReadMemory32(uint address)
        {
            return ReadPhysical32(address);
        }

        /// <summary>
        /// Write a 32-bit value to an ND-500 PHYSICAL address (big-endian).
        /// </summary>
        /// <param name="address">ND-500 physical byte address.</param>
        /// <param name="value">Value to store.</param>
        /// <remarks>
        /// The write twin of <see cref="ReadMemory32(uint)"/>; see its remarks for why this is a
        /// physical access and not a bare system-bus one. Both must move together - a table read
        /// through one route and written through the other is worse than either.
        /// </remarks>
        private void WriteMemory32(uint address, uint value)
        {
            WritePhysical32(address, value);
        }

        /// <summary>
        /// Read a single byte, extracted BIG-ENDIAN from its containing word.
        ///
        /// Several PCB fields are single bytes at unaligned offsets - pcb_md (186),
        /// pcb_ith (187), pcb_pia (200) - and the bus exposes no 8-bit read here.
        /// On the ND-500 the byte at offset N is at shift (24 - 8*(N and 3)) of the
        /// word containing it.
        /// </summary>
        private byte ReadMemory8(uint address)
        {
            uint word = ReadMemory32(address & ~3u);
            int shift = 24 - 8 * (int)(address & 3u);
            return (byte)((word >> shift) & 0xFF);
        }

        /// <summary>
        /// Read TOS from Domain Information Table
        /// </summary>
        /// <param name="domain">Domain number (0-255)</param>
        /// <returns>TOS value for domain</returns>
        private uint ReadDIT_TOS(byte domain)
        {
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Warning - DITBASE not initialized", Logger.LogLevel.Warning);
                return 0;
            }

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_TOS_OFFSET);
        }

        /// <summary>
        /// Write TOS to Domain Information Table
        /// </summary>
        private void WriteDIT_TOS(byte domain, uint value)
        {
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Warning - DITBASE not initialized", Logger.LogLevel.Warning);
                return;
            }

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            WriteMemory32(entryAddr + DIT_TOS_OFFSET, value);
        }

        /// <summary>
        /// Read LL from Domain Information Table
        /// </summary>
        private uint ReadDIT_LL(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_LL_OFFSET);
        }

        /// <summary>
        /// Write LL to Domain Information Table
        /// </summary>
        private void WriteDIT_LL(byte domain, uint value)
        {
            if (!regs.DitConfigured)
                return;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            WriteMemory32(entryAddr + DIT_LL_OFFSET, value);
        }

        /// <summary>
        /// Read HL from Domain Information Table
        /// </summary>
        private uint ReadDIT_HL(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_HL_OFFSET);
        }

        /// <summary>
        /// Write HL to Domain Information Table
        /// </summary>
        private void WriteDIT_HL(byte domain, uint value)
        {
            if (!regs.DitConfigured)
                return;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            WriteMemory32(entryAddr + DIT_HL_OFFSET, value);
        }

        /// <summary>
        /// Read THA from Domain Information Table
        /// </summary>
        private uint ReadDIT_THA(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_THA_OFFSET);
        }

        /// <summary>
        /// Write THA to Domain Information Table. Also called by THA:= (ND-05.009.4 16.27:
        /// "Registers residing in the domain information table are modified whenever they are changed.")
        /// </summary>
        internal void WriteDIT_THA(byte domain, uint value)
        {
            if (!regs.DitConfigured)
                return;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            WriteMemory32(entryAddr + DIT_THA_OFFSET, value);
        }

        // ───────────────────────────────────────────────────────
        // TRAP-CONTROL FIELDS
        //
        // These live in every PCB but were entirely absent from the old 16-byte
        // DIT model, so per-domain trap enables and mother-domain dispatch could
        // not be expressed at all.
        //
        // They matter because the LIVE OTE/MTE registers are not necessarily
        // loaded: measured on nd500x running NDIX, OTE1 and MTE1 read 0 for an
        // entire boot, so an emulator that consults only the registers sees every
        // trap as disabled. The real per-domain enables exist only here.
        // ───────────────────────────────────────────────────────

        /// <summary>Read a domain's Own Trap Enable (OTE2:OTE1) from the DIT</summary>
        /// <summary>
        /// The first word of the own trap enables as the program reads and loads it with OTE1 =:, OTE1 :=, SETE and CLTE.
        /// </summary>
        /// <remarks>
        /// In the machine the own enables are a word of the process that trap entry does not touch. ENTT only sets the mark "inside a trap
        /// handler", and the trap test leaves the own bits out while that mark is on: ND-05.009.4 6.2, "The Own Trap Enable register (OTE)
        /// is therefore cleared, forcing propagation to the mother domain". This processor takes the bits out of the register at trap entry
        /// and keeps them in <see cref="ProcessControlBlock.SavedOTE1"/>, from where RETT loads them back. So while the handler runs, the
        /// kept word is what the program reads and loads:
        ///  - OTE1 =: reads the word of the process with no test of the mark (ND-500 microprogram 10611, 000500B, 012461B, 012465B and 012466B).
        ///  - OTE1 := writes that word (012506B and 012516B), and the value is still there after RETT, which only takes the mark off (011756B and 011757B).
        ///  - Norsk Data's test program N500-VERIFY, module ERBE-ENTT, loads one enable bit, causes the trap, stores OTE1 in the handler
        ///    (program 228C) and compares it with the bit it loaded (block word 30, compared by the loop at 236C).
        /// </remarks>
        public uint OwnTrapEnables1
        {
            get
            {
                ProcessControlBlock pcb = GetPCB((byte)regs.CAD);
                return pcb.InsideTrapHandler ? pcb.SavedOTE1 : regs.OTE1;
            }

            internal set
            {
                ProcessControlBlock pcb = GetPCB((byte)regs.CAD);
                if (pcb.InsideTrapHandler)
                {
                    pcb.SavedOTE1 = value;
                }
                else
                {
                    regs.OTE1 = value;
                }
            }
        }

        /// <summary>
        /// The second word of the own trap enables as the program reads and loads it; see <see cref="OwnTrapEnables1"/>.
        /// </summary>
        public uint OwnTrapEnables2
        {
            get
            {
                ProcessControlBlock pcb = GetPCB((byte)regs.CAD);
                return pcb.InsideTrapHandler ? pcb.SavedOTE2 : regs.OTE2;
            }

            internal set
            {
                ProcessControlBlock pcb = GetPCB((byte)regs.CAD);
                if (pcb.InsideTrapHandler)
                {
                    pcb.SavedOTE2 = value;
                }
                else
                {
                    regs.OTE2 = value;
                }
            }
        }

        /// <summary>
        /// Writes the running domain's own trap enable register (OTE1, OTE2) into its domain
        /// information table. Called by the process bridge at every stop of a process.
        /// </summary>
        /// <returns>False when no table base is declared, so nothing was written.</returns>
        /// <remarks>
        /// <para><b>Where.</b> ND-05.009.4 (ND-500 Reference Manual) page 47, Table 6 "Domain
        /// Information Table": "Own trap enable 226B, 4 bytes, category O/M" - byte 150,
        /// <see cref="DIT_OTE1_OFFSET"/>. OTE is a 64-bit register whose low half is OTE1
        /// (page 25); the table lists 4 bytes and the next row is 236B, so OTE2 is taken to be
        /// the word at 232B (<see cref="DIT_OTE2_OFFSET"/>), the same word <see cref="ReadDIT_OTE"/>
        /// reads at a process start.</para>
        /// <para><b>Why.</b> SINTRAN's swapper decides "programmed trap" against "error 18, NO
        /// SUCH PAGE" from bit 29 (PRT) of OTE1 in this table, read after the process has stopped
        /// on the fault (nd-lang docs/measurements/ada-link-load-2026-12-01.md section 11, traced
        /// on nd100x). LINK-LOAD-ADA sets PRT itself with <c>OTE1:=</c>; without this write the
        /// table kept SINTRAN's 0 and the program got NO SUCH PAGE instead of its trap.</para>
        /// <para><b>When the write happens is an inference.</b> No manual states when a
        /// program-set OTE reaches the table. The swapper trace shows only that it must be there
        /// by the time the swapper reads it. Writing it at each stop is the owner's choice of
        /// 2026-12-01; the OTE1:=/OTE2:=/SETE/CLTE instructions are not changed.</para>
        /// <para><b>Inside a trap handler</b> the live OTE is not the domain's OTE: trap entry
        /// clears it and RETT reloads it from the domain information table (page 51, and page 68:
        /// "The OTE register is reloaded from the domain information table on return from the
        /// trap handler"). So while the handler runs the table keeps the value from before the
        /// trap, which this CPU holds in the domain's <see cref="ProcessControlBlock.SavedOTE1"/>.
        /// Same rule as nd500x/nd100x mfbus_store_own_trap_enables.</para>
        /// </remarks>
        public bool StoreOwnTrapEnablesInDIT()
        {
            // On the ND-500 they are in the register block of the process, and SaveProcessContextBlock has put them there.
            if (TrapEnablesAreInProcessBlock)
                return false;

            if (!regs.DitConfigured)
                return false;

            byte domain = (byte)regs.CED;
            ProcessControlBlock pcb = GetPCB(domain);
            uint ote1 = pcb.InsideTrapHandler ? pcb.SavedOTE1 : regs.OTE1;
            uint ote2 = pcb.InsideTrapHandler ? pcb.SavedOTE2 : regs.OTE2;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            WriteMemory32(entryAddr + DIT_OTE1_OFFSET, ote1);
            WriteMemory32(entryAddr + DIT_OTE2_OFFSET, ote2);
            return true;
        }

        private ulong ReadDIT_OTE(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_OTE1_OFFSET)
                 | ((ulong)ReadMemory32(entryAddr + DIT_OTE2_OFFSET) << 32);
        }

        /// <summary>Read a domain's Child Trap Enable (CTE2:CTE1) from the DIT.</summary>
        /// <param name="domain">Domain number, indexing the DIT.</param>
        /// <returns>The 64-bit child trap enable, or 0 when no DIT is configured.</returns>
        private ulong ReadDIT_CTE(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_CTE1_OFFSET)
                 | ((ulong)ReadMemory32(entryAddr + DIT_CTE2_OFFSET) << 32);
        }

        /// <summary>Read a domain's Trap Enable Modification Mask (TEMM2:TEMM1) from the DIT.</summary>
        /// <param name="domain">Domain number, indexing the DIT.</param>
        /// <returns>The 64-bit modification mask, or 0 when no DIT is configured.</returns>
        private ulong ReadDIT_TEMM(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_TEMM1_OFFSET)
                 | ((ulong)ReadMemory32(entryAddr + DIT_TEMM2_OFFSET) << 32);
        }

        /// <summary>
        /// Takes the trap enable modification mask of the running domain from its domain information table, as the ND-5000 does.
        /// </summary>
        /// <remarks>
        /// The mask has no register of its own in the ND-5000: OTE1:=, OTE2:=, SETE, CLTE, TEMM1=: and TEMM2=: read it from the table each time
        /// (words 012137B, 012076B and 012230B). Without a table the value of the domain file stays. The ND-500 has the mask in the register
        /// block of the process, from where it came at the start: see <see cref="TrapEnablesAreInProcessBlock"/>.
        /// </remarks>
        internal void TakeTrapEnableMaskFromDIT()
        {
            if (!regs.DitConfigured || Generation != Servicer.Nd500Generation.ND5000)
            {
                return;
            }

            ulong temm = ReadDIT_TEMM((byte)regs.CED);
            regs.TEMM1 = (uint)temm;
            regs.TEMM2 = (uint)(temm >> 32);
        }

        /// <summary>Read a domain's Mother Trap Enable (MTE2:MTE1) from the DIT</summary>
        private ulong ReadDIT_MTE(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return ReadMemory32(entryAddr + DIT_MTE1_OFFSET)
                 | ((ulong)ReadMemory32(entryAddr + DIT_MTE2_OFFSET) << 32);
        }

        /// <summary>Read a domain's Mother Domain number (pcb_md)</summary>
        private byte ReadDIT_MotherDomain(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return (byte)ReadMemory8(entryAddr + DIT_MD_OFFSET);
        }

        /// <summary>
        /// Makes THA and the right to privileged instructions those of the domain now executing. To be called after a trap, a return from one or a
        /// register block has changed CED; nothing is done without a domain information table.
        /// </summary>
        internal void TakeStateOfDomain()
        {
            if (regs.DitConfigured)
            {
                regs.THA = ReadDIT_THA((byte)regs.CED);
                regs.ST.PIA = ReadDIT_PrivilegedAllowed((byte)regs.CED);
            }
        }

        /// <summary>
        /// Notes in the table of the executing domain that it is, or is not any more, in a trap handler.
        /// </summary>
        /// <param name="inside">
        /// True at the entry of the handler, false at its end.
        /// </param>
        /// <remarks>
        /// ND-5000: SET_IN_TRAP (013733B) and RETT (014435B, 014436B), byte 273B. The ND-500 has the flag in the register block of the process.
        /// </remarks>
        internal void WriteDomainInsideTrapHandler(bool inside)
        {
            if (regs.DitConfigured && Generation != Servicer.Nd500Generation.ND500)
            {
                WriteMemory8(regs.DITBASE + (regs.CED & 0xFF) * DIT_ENTRY_SIZE + DIT_ITH_OFFSET, inside ? (byte)1 : (byte)0);
            }
        }

        /// <summary>Read a domain's Inside Trap Handler flag (pcb_ith)</summary>
        private byte ReadDIT_InsideTrapHandler(byte domain)
        {
            if (!regs.DitConfigured)
                return 0;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return (byte)ReadMemory8(entryAddr + DIT_ITH_OFFSET);
        }

        /// <summary>Read a domain's Privileged-Instructions-Allowed flag (pcb_pia, bit 0)</summary>
        private bool ReadDIT_PrivilegedAllowed(byte domain)
        {
            if (!regs.DitConfigured)
                return false;

            uint entryAddr = regs.DITBASE + (uint)(domain * DIT_ENTRY_SIZE);
            return (ReadMemory8(entryAddr + DIT_PIA_OFFSET) & 1) != 0;
        }

        /// <summary>
        /// Find the domain that handles <paramref name="trapBit"/> for a trap taken in
        /// <paramref name="startDomain"/>, or null if nothing up the chain handles it.
        ///
        /// The walk of the ND-5000 microprogram (MICRO-5800-B30 013730B-014007B):
        ///  - the domain itself handles it when its OWN enable is on and it is not in a handler;
        ///  - else its mother, when she is not in a handler and her CHILD enable (CTE) has the bit;
        ///  - else her mother in turn. A domain that is its own mother is the top: nobody handles it.
        /// It asks the mother's CTE and not the child's MTE, which was used here until 2027-01-01. The manual has it the same way: "A bit set in the
        /// CTE indicates that this domain has a trap handler routine to be used when the corresponding trap condition occurs in child domains"
        /// (ND-05.009.4 6.3). The mother does NOT have to own-enable it as well. NDIX: user PCBs own-enable nothing (vm_machdep.c:53 sets
        /// pcb_ote1 = pcb_ote2 = 0), the kernel's CTE is T_CMTE1 = 0xF413D800, and its own T_KOTE1 = 0xD601D800 lacks exactly SIT, BPT and PRT.
        ///
        /// PRT is the load-bearing one: it is how NDIX delivers every pending signal,
        /// profiling tick and reschedule. The same as nd500x nd500_trap_maybe_cross_domain().
        /// </summary>
        private byte? FindTrapHandlerDomain(byte startDomain, ulong trapBit)
        {
            if (!regs.DitConfigured)
                return null;

            // The enables of the running domain are the live registers too: they are 0 in a handler.
            byte d = startDomain;
            ulong own = ReadDIT_OTE(d) | ((ulong)regs.OTE2 << 32) | regs.OTE1;
            if ((own & trapBit) != 0 && ReadDIT_InsideTrapHandler(d) == 0)
                return d;                          // this domain handles it itself

            for (int hops = 0; hops < MAX_DOMAINS; hops++)
            {
                byte mother = ReadDIT_MotherDomain(d);
                if (mother == d)
                    return null;                   // top of the tree
                d = mother;
                if (ReadDIT_InsideTrapHandler(d) == 0 && (ReadDIT_CTE(d) & trapBit) != 0)
                    return d;
            }
            return null;
        }

        /// <summary>
        /// Write a single byte, read-modify-write through the containing big-endian word.
        /// Needed for the byte-wide PCB fields at unaligned offsets (pcb_md 186,
        /// pcb_ith 187, pcb_pia 200).
        /// </summary>
        private void WriteMemory8(uint address, byte value)
        {
            uint aligned = address & ~3u;
            int shift = 24 - 8 * (int)(address & 3u);
            uint word = ReadMemory32(aligned);
            word = (word & ~(0xFFu << shift)) | ((uint)value << shift);
            WriteMemory32(aligned, word);
        }

        /// <summary>
        /// Mother-domain trap dispatch. If <paramref name="trapBit"/> is handled by a
        /// domain other than the current one, save the trapping context into the handler
        /// domain's DIT trap area and switch CED/CAD to it.
        ///
        /// This MUST happen before the handler vector is read, because THA points into
        /// the kernel u-area (segment 29) and a user domain has no data capability for
        /// it. Dispatching PRT without the switch failed with
        ///     [MMU] No data capability! domain=3 segment=29 vaddr=0xE80007B0
        ///     [TRAP] No trap handler at THA[29]
        ///
        /// THA is the one in the table of the handling domain (014011B, 014012B: word 266B). NDIX sets it for each process and nesting level with THA:= in
        /// the kernel's __resume, and THA:= writes the table. TOS, LL and HL stay those of the trapping program: that is what lets the register block ENTT
        /// saves - and RETT restores - carry that program's stack state. The same as nd500x nd500_trap_maybe_cross_domain().
        /// </summary>
        /// <param name="trapBit">
        /// The trap.
        /// </param>
        /// <returns>
        /// False when no domain handles it, so that it is to be reported. True without a domain information table, where there is nobody else to ask, and
        /// for the ND-500, which has looked at the own enable already and has the flag of the handler in the register block of the process.
        /// </returns>
        private bool SwitchToTrapHandlerDomain(ulong trapBit)
        {
            _handlingDomainChanged = false;
            if (!regs.DitConfigured || TrapEnablesAreInProcessBlock)
                return true;

            byte current = (byte)regs.CED;
            byte? handler = FindTrapHandlerDomain(current, trapBit);
            if (handler == null)
                return false;
            if (handler.Value == current)
                return true;

            byte h = handler.Value;
            uint entryAddr = regs.DITBASE + (uint)(h * DIT_ENTRY_SIZE);

            // Save the trapping context into the HANDLER domain's trap area
            WriteMemory8(entryAddr + DIT_TRAPPED_OFFSET, current);
            WriteMemory8(entryAddr + DIT_TRAP_ALT_OFFSET, (byte)regs.CAD);
            WriteMemory32(entryAddr + DIT_TRAP_ST1_OFFSET, regs.ST1);
            WriteMemory32(entryAddr + DIT_TRAP_ST2_OFFSET, regs.ST2);

            _handlingDomainChanged = true;
            _domainBeforeTrap = regs.CED;
            _alternativeDomainBeforeTrap = regs.CAD;

            // CAD <- trapping domain, CED <- handling mother domain
            regs.CAD = current;
            regs.CED = h;
            TakeStateOfDomain();

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Trap 0x{trapBit:X} delegated: domain {current} -> mother {h} (THA=0x{regs.THA:X8})",
                    Logger.LogLevel.CPU);
            }

            return true;
        }

        /// <summary>
        /// Save complete domain state to DIT
        /// </summary>
        private void SaveDomainStateToDIT(byte domain)
        {
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Warning - Cannot save domain state, DITBASE not initialized", Logger.LogLevel.Warning);
                return;
            }

            WriteDIT_TOS(domain, regs.TOS);
            WriteDIT_LL(domain, regs.LL);
            WriteDIT_HL(domain, regs.HL);
            WriteDIT_THA(domain, regs.THA);

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Saved domain {domain} state to DIT: TOS=0x{regs.TOS:X8}, LL=0x{regs.LL:X8}, THA=0x{regs.THA:X8}",
                    Logger.LogLevel.CPU);
            }
        }

        /// <summary>
        /// Loads a domain's trap configuration - THA and the four trap-enable pairs - from its DIT entry.
        /// </summary>
        /// <param name="domain">
        /// Domain number, indexing the DIT.
        /// </param>
        /// <remarks>
        /// Called from BOTH domain entry (<see cref="LoadDomainStateFromDIT"/>) and process start,
        /// which are different events needing the same fields. One method rather than two copies:
        /// the offsets are subtle enough that a second copy would drift.
        /// </remarks>
        private void LoadTrapConfigFromDIT(byte domain)
        {
            // THE TRAP CONFIGURATION COMES FROM THE DIT. Two microcode paths establish that, and
            // it matters which is which - see the provenance note at the end of this comment.
            //
            // (1) CNTXTLOAD @0o14742 - the PROCESS context load. Its tail reads DPA-relative DIT
            //     bytes at +0x16, +0x26, +0x3B, +0x48 and writes the TE register at 0o15103
            //     (D,IDU,TE) and 0o15104 (D,MIC,TE).
            //
            // (2) The LOADCT_* family - EIGHT routines dispatched from the guarded chain at
            //     0o11025..0o11044, each reading one DPA-relative DIT field:
            //
            //   LOADCT_TOS  0o11163  DPA+0x3C     LOADCT_OTE  0o11175  DPA+0x16 / +0x1A
            //   LOADCT_LL   0o11164  DPA+0x40     LOADCT_CTE  0o11200  DPA+0x1E / +0x22
            //   LOADCT_HL   0o11165  DPA+0x44     LOADCT_MTE  0o11203  DPA+0x26 / +0x2A
            //   LOADCT_THA  0o11166  DPA+0x36     LOADCT_TEMM 0o11206  DPA+0x2E / +0x32
            //
            // DPA = PcbBase + domain*256 + 0x80, so DPA+n is PCB offset 0x80+n. All twelve reads
            // land exactly on a `struct pcb` field start (NDIX-C machine/pcb.h). Raw-decoded by
            // MicrowordDecodeTests.ContextLoad_TrapConfigRoutines_RawDecodeDump - RAW, because the
            // rendered listing mis-renders MARG, which is the field being read here.
            //
            // PROVENANCE, STATED HONESTLY BECAUSE THE FIRST VERSION OF THIS COMMENT OVERSTATED IT.
            // LOADCT_1 is reached from 0o001041, which is the MACRO-INSTRUCTION dispatch band - so
            // the LOADCT_* family implements a load-context INSTRUCTION, not automatic domain
            // entry. It proves the DIT holds these fields and gives their exact offsets; it does
            // NOT prove that a cross-domain CALL loads them, which is the event this method serves.
            // What supports THIS trigger is (1) above plus the architecture: the registers are
            // per-domain, so entering a domain has to establish them from somewhere, and the DIT
            // is the only per-domain store. That is reasoning, not a carve. Graded [D].
            //
            // TO SETTLE IT: seed distinct OTE/CTE/MTE/TEMM values in two domains' DIT entries,
            // execute a cross-domain CALL on the microword CpuND5000UC, and read the registers back.
            // Until then this is the defensible default - the alternative, leaving the previous
            // domain's enables in place across a domain switch, is definitely wrong.
            //
            // This used to load only the first four, so the local-trap-enable gate - which reads
            // regs.OTE*/regs.MTE* - saw whatever was left in those registers by something earlier
            // rather than the entering domain's configuration. SINTRAN writes all of them during
            // place-domain (twelve PHYSWR over ND-500 physical 0x96..0xC7), so the configuration
            // was being installed and then ignored.
            //
            // WHY THIS WAS NOT DONE SOONER, since the comment history matters: the manual
            // (ND-05.022.1 Table 1) lists OTE/MTE as living in "a different gate array" while THA,
            // CTE and TEMM reside "only in the Domain Information Table", and that was misread as
            // "OTE/MTE are not loaded from the table". Residency says where the LIVE COPY lives,
            // not who fills it. The LOADCT_* routine names settle it.
            ulong ote = ReadDIT_OTE(domain);
            regs.OTE1 = (uint)ote;
            regs.OTE2 = (uint)(ote >> 32);

            ulong cte = ReadDIT_CTE(domain);
            regs.CTE1 = (uint)cte;
            regs.CTE2 = (uint)(cte >> 32);

            ulong mte = ReadDIT_MTE(domain);
            regs.MTE1 = (uint)mte;
            regs.MTE2 = (uint)(mte >> 32);

            ulong temm = ReadDIT_TEMM(domain);
            regs.TEMM1 = (uint)temm;
            regs.TEMM2 = (uint)(temm >> 32);

            regs.THA = ReadDIT_THA(domain);
        }

        /// <summary>
        /// Fill ONLY the trap handler address from the domain information table, leaving the
        /// trap-enable registers exactly as the running program left them.
        /// </summary>
        /// <param name="domain">Domain number, indexing the DIT.</param>
        /// <remarks>
        /// <para><b>Why this exists as a separate method</b></para>
        /// A process RESTORE is not a process START. The restore path called
        /// <see cref="LoadTrapConfigFromDIT"/> to fill a THA that the context block does not
        /// carry, and that method also assigns OTE, CTE, MTE and TEMM from the PCB - so every
        /// context switch reset the RUNNING program's own trap enables to SINTRAN's static
        /// zeros.
        /// <para>
        /// MEASURED, standoff 283. cpu-stat turns its own traps on at <c>0x080047B2</c>
        /// (<c>ote1=: r4</c>, OR a mask from static data, <c>ote1:= r4</c>) and the trail reads:
        /// </para>
        /// <para>
        /// <c>277 OTE1 0x00000000 -&gt; 0x0F01DA00 PC=0x080047B5 PS=10 | Instructionset.Ote1Set</c>
        /// </para>
        /// <para>
        /// <c>279 OTE1 0x0F01DA00 -&gt; 0x00000000 PC=0x08008255 PS=3 | LoadTrapConfigFromDIT</c>
        /// </para>
        /// <para>
        /// Two entries apart, and never set again in the whole run. Bit 27 of `0x0F01DA00` is STO,
        /// which is precisely the trap the program's heap allocator depends on: a fresh heap has
        /// every free list empty, so the first <c>GETB</c> correctly raises STO and the handler at
        /// <c>0x0800415A</c> is meant to grow the heap through MON 422B GSWSP and retry. With the
        /// enable cleared the trap is never delivered, <c>GETB</c> returns leaving its destination
        /// register unchanged, and the program stores that stale value as an allocated pointer.
        /// </para>
        /// <para><b>Why THA is still filled, and only THA</b></para>
        /// The ND-5000 context save writes no THA slot (the microcode sweep finds zero writes to
        /// <c>ctx+0x58</c>), so a restore reads zero there and the dispatch gate requires a
        /// non-zero handler address. The handler address is a property of the DOMAIN and does not
        /// change while a process runs, so refilling it from the domain's own table is safe. The
        /// ENABLES are a property of the RUNNING PROGRAM, which changes them with
        /// <c>ote1:=</c>/<c>ote2:=</c>, so refilling those destroys live state.
        /// <para>
        /// The full <see cref="LoadTrapConfigFromDIT"/> is still correct at process START and at
        /// cross-domain entry, where there is no previous program state to preserve, and both of
        /// those callers are unchanged.
        /// </para>
        /// </remarks>
        private void LoadTrapHandlerAddressFromDIT(byte domain)
        {
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Warning - Cannot load trap handler address, DITBASE not initialized",
                    Logger.LogLevel.Warning);
                return;
            }

            regs.THA = ReadDIT_THA(domain);
        }

        /// <summary>
        /// Load complete domain state from DIT
        /// </summary>
        private void LoadDomainStateFromDIT(byte domain)
        {
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Warning - Cannot load domain state, DITBASE not initialized", Logger.LogLevel.Warning);
                return;
            }

            regs.TOS = ReadDIT_TOS(domain);
            regs.LL = ReadDIT_LL(domain);
            regs.HL = ReadDIT_HL(domain);
            regs.THA = ReadDIT_THA(domain);

            // The trap configuration is a separate concern with its own provenance - see
            // LoadTrapConfigFromDIT. Shared with the PROCESS-START path, which needs the same
            // fields for a different event, so it lives in one method rather than two copies.
            LoadTrapConfigFromDIT(domain);

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Loaded domain {domain} state from DIT: TOS=0x{regs.TOS:X8}, LL=0x{regs.LL:X8}, THA=0x{regs.THA:X8}",
                    Logger.LogLevel.CPU);
            }
        }

        /// <summary>
        /// Save caller context to TARGET domain's PCB.pcb_call structure
        /// This is CRITICAL for proper cross-domain call handling.
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 881-895
        /// </summary>
        /// <param name="targetDomain">Target domain being called</param>
        /// <param name="callingDomain">Current domain making the call</param>
        /// <param name="callingP">P register of calling domain</param>
        /// <param name="callingB">B register of calling domain</param>
        private void SaveCallerContextToPCB(byte targetDomain, byte callingDomain, uint callingP, uint callingB)
        {
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Warning - Cannot save caller context, DITBASE not initialized", Logger.LogLevel.Warning);
                return;
            }

            // PCB address for target domain
            uint targetPCBAddress = regs.DITBASE + (uint)(targetDomain * PCB_SIZE);

            // Write to pcb_call structure in TARGET domain's PCB
            Bus.WriteMemory(targetPCBAddress + PCB_CALL_CE_OFFSET, callingDomain);        // pcb_call.call_ce
            Bus.WriteMemory(targetPCBAddress + PCB_CALL_CA_OFFSET, callingDomain);        // pcb_call.call_ca (same as CE)
            Bus.WriteMemory(targetPCBAddress + PCB_CALL_X_OFFSET, 0);                    // pcb_call.call_x (reserved)
            WriteMemory32(targetPCBAddress + PCB_CALL_P_OFFSET, callingP);                     // pcb_call.call_p
            WriteMemory32(targetPCBAddress + PCB_CALL_B_OFFSET, callingB);                     // pcb_call.call_b

            // DOMAIN CALL TRACING: Log PCB context switch information
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500 DOMAIN] PCB CONTEXT SAVE: Domain {targetDomain}", Logger.LogLevel.CPU);
                Logger.Log($"  PCB Address:  0x{targetPCBAddress:X8}", Logger.LogLevel.CPU);
                Logger.Log($"  Call Context: CE={callingDomain}, CA={callingDomain}", Logger.LogLevel.CPU);
                Logger.Log($"  Saved Regs:   P=0x{callingP:X8}, B=0x{callingB:X8}", Logger.LogLevel.CPU);
            }
        }

        /// <summary>
        /// Load caller context from PCB.pcb_call structure for domain return
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 156-196
        /// </summary>
        /// <param name="domain">Domain to read pcb_call from</param>
        /// <param name="callingDomain">Output: calling domain number</param>
        /// <param name="callingP">Output: saved P register</param>
        /// <param name="callingB">Output: saved B register</param>
        private void LoadCallerContextFromPCB(byte domain, out byte callingDomain, out uint callingP, out uint callingB)
        {
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Warning - Cannot load caller context, DITBASE not initialized", Logger.LogLevel.Warning);
                callingDomain = 0;
                callingP = 0;
                callingB = 0;
                return;
            }

            // PCB address for domain
            uint pcbAddress = regs.DITBASE + (uint)(domain * PCB_SIZE);

            // Read from pcb_call structure
            callingDomain = Bus.ReadMemory(pcbAddress + PCB_CALL_CE_OFFSET);
            callingP = ReadMemory32(pcbAddress + PCB_CALL_P_OFFSET);
            callingB = ReadMemory32(pcbAddress + PCB_CALL_B_OFFSET);

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Loaded caller context from PCB[{domain}]: CE={callingDomain}, P=0x{callingP:X8}, B=0x{callingB:X8}",
                    Logger.LogLevel.CPU);
            }
        }

        // ═══════════════════════════════════════════════════════
        // DOMAIN SWITCHING
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Perform domain switch from current domain to target domain
        ///
        /// This saves the current domain state to its DIT entry,
        /// loads the target domain state from DIT, and updates CAD/CED registers.
        ///
        /// Called from ENTM instruction when cross-domain call detected.
        ///
        /// Domain Switch Flow:
        /// 1. Save caller context to TARGET domain's PCB.pcb_call structure
        /// 2. Save current domain registers (TOS, LL, HL, THA) to DIT[CAD]
        /// 3. Update CAD and CED to target domain
        /// 4. Load target domain registers from DIT[target]
        /// 5. Mark domain boundary in stack frame (PREVB=0, RETA=0)
        /// 6. Update PCB state if MMU enabled
        ///
        /// Reference: DOMAIN_CHANGE_IMPLEMENTATION.md lines 467-505
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 881-895
        /// </summary>
        /// <param name="targetDomain">Domain to switch to (0-255)</param>
        /// <param name="newStackBase">New B register value (stack base)</param>
        public void PerformDomainSwitch(byte targetDomain, uint newStackBase)
        {
            byte oldDomain = (byte)regs.CAD;

            if (targetDomain >= MAX_DOMAINS)
            {
                Logger.Log($"ND-500: Domain switch FAILED - invalid target domain {targetDomain}", Logger.LogLevel.Warning);
                TrapIllegalOperand(regs.PC, $"Invalid target domain {targetDomain}");
                return;
            }

            // DOMAIN CALL TRACING: Log cross-domain call with full context
            // This provides basic tracing of domain switches for debugging cross-domain calls
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500 DOMAIN] CROSS-DOMAIN CALL: Domain {oldDomain} → Domain {targetDomain}",
                    Logger.LogLevel.CPU);
                Logger.Log($"  Call Site:    PC=0x{regs.PC:X8}",
                    Logger.LogLevel.CPU);
                Logger.Log($"  Caller State: P=0x{regs.P:X8}, B=0x{regs.B:X8}, TOS=0x{regs.TOS:X8}",
                    Logger.LogLevel.CPU);
                Logger.Log($"  Target Stack: B=0x{newStackBase:X8}",
                    Logger.LogLevel.CPU);
            }

            // STEP 1: Save caller context to TARGET domain's PCB.pcb_call structure
            // This is CRITICAL - context is saved in TARGET domain, not source
            SaveCallerContextToPCB(targetDomain, oldDomain, regs.P, regs.B);

            // STEP 2: Save current domain state to DIT
            SaveDomainStateToDIT(oldDomain);

            // STEP 3: Update domain registers
            regs.CAD = targetDomain;
            regs.CED = targetDomain;

            // STEP 4: Load new domain state from DIT
            LoadDomainStateFromDIT(targetDomain);

            // STEP 5: Update B register to new stack
            regs.B = newStackBase;

            // STEP 6: Mark domain boundary in stack frame
            // PREVB=0 and RETA=0 indicate cross-domain call
            // This prevents RET from underflowing into calling domain's stack
            WriteMemory32(newStackBase + 0, 0);  // B.PREVB = 0 (domain boundary)
            WriteMemory32(newStackBase + 4, 0);  // B.RETA = 0 (domain boundary)

            // STEP 7: Update PCB state if MMU enabled
            if ((programMMUEnabled || dataMMUEnabled) && PCBTable != null)
            {
                // Update current executing domain in PCB
                if (oldDomain < MAXDOM)
                    PCBTable[oldDomain].CurrentExecutingDomain = targetDomain;

                if (targetDomain < MAXDOM)
                {
                    PCBTable[targetDomain].CurrentExecutingDomain = targetDomain;
                    PCBTable[targetDomain].CallingDomain = oldDomain;
                }
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Domain switch complete: CAD={regs.CAD}, TOS=0x{regs.TOS:X8}, LL=0x{regs.LL:X8}, B=0x{regs.B:X8}",
                    Logger.LogLevel.CPU);
            }
        }

        /// <summary>
        /// Perform domain return from current domain back to calling domain
        ///
        /// This reverses a domain switch, restoring the calling domain state from DIT.
        /// Called from RET instruction when domain boundary detected (PREVB=0, RETA=0).
        ///
        /// Domain Return Flow:
        /// 1. Detect domain boundary (PREVB=0, RETA=0)
        /// 2. Load caller context from current domain's PCB.pcb_call structure
        /// 3. Save current domain state to DIT[CAD]
        /// 4. Restore calling domain state from DIT[calling]
        /// 5. Update CAD and CED to calling domain
        /// 6. Restore B and P registers from PCB
        ///
        /// Reference: DOMAIN_CHANGE_IMPLEMENTATION.md lines 538-579
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 156-196
        /// </summary>
        /// <returns>True if domain return performed, false if stack underflow</returns>
        public bool PerformDomainReturn()
        {
            byte currentDomain = (byte)regs.CAD;

            // STEP 1: Load caller context from current domain's PCB.pcb_call structure
            LoadCallerContextFromPCB(currentDomain, out byte callingDomain, out uint savedP, out uint savedB);

            if (callingDomain == currentDomain || callingDomain >= MAX_DOMAINS)
            {
                // Stack underflow within same domain or invalid calling domain
                Logger.Log($"ND-500: Stack underflow detected in domain {currentDomain}", Logger.LogLevel.Warning);
                TrapStackUnderflow(regs.PC);
                return false;
            }

            // DOMAIN CALL TRACING: Log cross-domain return with full context
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500 DOMAIN] CROSS-DOMAIN RETURN: Domain {currentDomain} → Domain {callingDomain}",
                    Logger.LogLevel.CPU);
                Logger.Log($"  Return Site:  PC=0x{regs.PC:X8}",
                    Logger.LogLevel.CPU);
                Logger.Log($"  Restored:     P=0x{savedP:X8}, B=0x{savedB:X8}",
                    Logger.LogLevel.CPU);
                Logger.Log($"  Boundary:     PREVB=0, RETA=0 (domain boundary marker)",
                    Logger.LogLevel.CPU);
            }

            // STEP 2: Save current domain state to DIT
            SaveDomainStateToDIT(currentDomain);

            // STEP 3: Restore calling domain state from DIT
            LoadDomainStateFromDIT(callingDomain);

            // STEP 4: Update domain registers
            regs.CAD = callingDomain;
            regs.CED = callingDomain;

            // STEP 5: Restore B and P from PCB.pcb_call structure
            if (savedB != 0)
                regs.B = savedB;

            if (savedP != 0)
                regs.P = savedP;
                NoteJump();

            // STEP 6: Clear K flag (exiting from subroutine)
            regs.ST.K = false;

            // STEP 7: Update PCB state if MMU enabled
            if ((programMMUEnabled || dataMMUEnabled) && PCBTable != null && callingDomain < MAXDOM)
            {
                PCBTable[callingDomain].CurrentExecutingDomain = callingDomain;
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] Domain return complete: CAD={regs.CAD}, P=0x{regs.P:X8}, B=0x{regs.B:X8}",
                    Logger.LogLevel.CPU);
            }

            return true;
        }

        /// <summary>
        /// Check if current stack frame marks a domain boundary
        /// Domain boundaries are marked by PREVB=0 and RETA=0
        /// </summary>
        /// <returns>True if at domain boundary</returns>
        public bool IsAtDomainBoundary()
        {
            uint prevB = ReadMemory32(regs.B + 0);
            uint retA = ReadMemory32(regs.B + 4);

            return (prevB == 0 && retA == 0);
        }

        // ═══════════════════════════════════════════════════════
        // HELPER METHODS
        // ═══════════════════════════════════════════════════════

        /// <summary>
        /// Get calling domain from DIT or PCB
        /// </summary>
        private byte GetCallingDomainFromDIT()
        {
            // If MMU enabled, check PCB for calling domain
            if ((programMMUEnabled || dataMMUEnabled) && PCBTable != null)
            {
                byte currentDomain = (byte)regs.CAD;
                if (currentDomain < MAXDOM)
                {
                    ProcessControlBlock pcb = PCBTable[currentDomain];
                    return pcb.CallingDomain;
                }
            }

            // Fallback: Assume calling domain is kernel (Domain 0)
            // This is safe because user programs typically call kernel services
            return KERNEL_DOMAIN;
        }

        /// <summary>
        /// Get saved B register from DIT for domain return
        ///
        /// Note: The ND-500 specification stores B in the calling domain's stack,
        /// not in DIT. This is a simplified implementation.
        ///
        /// In a full implementation, ENTM would save B to the calling stack
        /// and RET would restore it from there.
        /// </summary>
        private uint GetSavedBFromDIT(byte domain)
        {
            // Full implementation would read from stack
            // For now, return 0 to indicate no saved value
            return 0;
        }

        /// <summary>
        /// Get saved P register from DIT for domain return
        ///
        /// Note: The ND-500 specification stores P in the calling domain's stack,
        /// not in DIT. This is a simplified implementation.
        /// </summary>
        private uint GetSavedPFromDIT(byte domain)
        {
            // Full implementation would read from stack
            // For now, return 0 to indicate no saved value
            return 0;
        }

        /// <summary>
        /// Initialize domain system at CPU startup
        /// Sets CAD=0 (kernel domain), initializes DITBASE if needed
        /// </summary>
        public void InitializeDomainSystem()
        {
            // Start in kernel domain (domain 0)
            regs.CAD = KERNEL_DOMAIN;
            regs.CED = KERNEL_DOMAIN;

            // Default LL = 0 (no memory protection initially)
            regs.LL = 0;
            regs.HL = 0;

            // DITBASE should be set by bootloader
            // For now, set to 0 (will be initialized later)
            if (!regs.DitConfigured)
            {
                Logger.Log("ND-500: Domain system initialized - DITBASE not set (will be configured by bootloader)", Logger.LogLevel.Machine);
            }
            else
            {
                Logger.Log($"ND-500: Domain system initialized - DITBASE=0x{regs.DITBASE:X8}", Logger.LogLevel.Machine);
            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log("[ND-500] Domain system initialized: CAD=0 (kernel), LL=0 (no protection)",
                    Logger.LogLevel.CPU);
            }
        }

        /// <summary>
        /// Loads this process's domain state (TOS, LL, HL, THA and the trap configuration) from the
        /// domain information table on its OWN process segment, the way the microcode does at
        /// context load.
        /// </summary>
        /// <returns>
        /// False when there is no process segment or the physical segment table cannot resolve it -
        /// the caller should say so rather than carry on with whatever the registers held.
        /// </returns>
        /// <remarks>
        /// <para><b>Why the base is not a register</b></para>
        /// The domain information table base is PER PROCESS: it lives on the process segment named
        /// by PS. Measured in one run - the swapper's is PST[3] = 0x00074000 and the domain's is
        /// PST[10] = 0x000D9000 - so a single DITBASE register holds whichever process started last
        /// and is wrong for the other. The microcode never uses a global base either: CED_TO_DIT
        /// (0o12035-0o12043) computes DPA from the process segment plus CED*256, and TRAPSET3 reads
        /// the fields off DPA (+0x3C pcb_tos, +0x40/+0x44 pcb_ll/pcb_hl, +0x3B pcb_ith,
        /// +0x48 pcb_pia).
        /// <para>
        /// Needed because the domain died on "ENTS stack overflow" - the test is
        /// <c>newB + demand &gt;= TOS</c> and TOS was zero - while its PCB held
        /// <c>TOS=0x00000400</c> and <c>tha=0x08001628</c>, both supplied by SINTRAN and neither
        /// loaded by the start path. Same class as the missing NoteLoadedProcess: a field the guest
        /// filled that our start never read. [standoff 271]
        /// </para>
        /// </remarks>
        public bool LoadDomainStateFromProcessSegment()
        {
            if (regs.PS == 0)
                return false;

            // Offset 0 of the process segment is PCB/domain 0; LoadDomainStateFromDIT adds
            // domain * 256 itself, so declare the TABLE base here, not the domain's entry.
            if (!TryResolvePhysicalSegment(regs.PS, 0, out uint pcbTableBase))
                return false;

            DeclareDitBase(pcbTableBase);
            LoadDomainStateFromDIT((byte)regs.CED);
            return true;
        }

        /// <summary>
        /// Re-derive DITBASE from the CURRENT process segment (PS) without touching TOS/LL/HL/THA
        /// or the trap enables - the base half of <see cref="LoadDomainStateFromProcessSegment"/>.
        /// Called on every context load so a switch back to a parked process gets its own table
        /// (two-process audit finding 8). False when PS is 0 or has no PST entry yet; DITBASE is
        /// then left as it was, which the caller's THA fill already tolerates.
        /// </summary>
        public bool RedeclareDitBaseFromProcessSegment()
        {
            if (regs.PS == 0)
                return false;
            if (!TryResolvePhysicalSegment(regs.PS, 0, out uint pcbTableBase))
                return false;
            DeclareDitBase(pcbTableBase);
            return true;
        }

        /// <summary>
        /// Declares where the Domain Information Table lives WITHOUT touching its contents.
        /// </summary>
        /// <param name="ditBaseAddress">
        /// Physical base address of the DIT. Zero is legal and is what the octobus lane uses.
        /// </param>
        /// <remarks>
        /// <para><b>Use this when the GUEST owns the table, and <see cref="SetupDIT"/> when we do.</b></para>
        /// <see cref="SetupDIT"/> zeroes every 256-byte PCB after setting the base. That is right
        /// for a lane where the emulator builds the table and DESTRUCTIVE for one where the guest
        /// wrote it: on the octobus lane SINTRAN writes twelve trap-config words during
        /// place-domain, and clearing them reproduces the exact <c>THA=0</c> symptom this whole
        /// change exists to remove - which would read as "the fix did nothing" rather than as a new
        /// bug. Pinned by
        /// <c>TestND500_DitBaseZeroIsAValidBase.DeclaringTheBase_DoesNotEraseATableTheGuestWrote</c>.
        /// </remarks>
        public void DeclareDitBase(uint ditBaseAddress)
        {
            regs.DITBASE = ditBaseAddress;
            regs.DitConfigured = true;
        }

        /// <summary>
        /// Set up Domain Information Table in memory
        /// This should be called by the bootloader or OS initialization code
        /// </summary>
        /// <param name="ditBaseAddress">Physical address of DIT (typically in Domain 0)</param>
        public void SetupDIT(uint ditBaseAddress)
        {
            regs.DITBASE = ditBaseAddress;
            regs.DitConfigured = true;

            // Clear all DIT entries. Each entry is a full 256-byte PCB, so zero the
            // whole thing rather than only the four words the old 16-byte model knew
            // about - otherwise the trap-control fields keep whatever was in memory.
            for (int domain = 0; domain < MAX_DOMAINS; domain++)
            {
                uint entryAddr = ditBaseAddress + (uint)(domain * DIT_ENTRY_SIZE);
                for (int off = 0; off < DIT_ENTRY_SIZE; off += 4)
                    WriteMemory32(entryAddr + (uint)off, 0);
            }

            Logger.Log($"ND-500: DIT initialized at 0x{ditBaseAddress:X8} ({MAX_DOMAINS} domains)", Logger.LogLevel.Machine);

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] DIT initialized: base=0x{ditBaseAddress:X8}, size={MAX_DOMAINS * DIT_ENTRY_SIZE} bytes",
                    Logger.LogLevel.CPU);
            }
        }

        /// <summary>
        /// Get current domain information for debugging
        /// </summary>
        public string GetDomainInfo()
        {
            return $"Domain {regs.CAD}: TOS=0x{regs.TOS:X8}, LL=0x{regs.LL:X8}, HL=0x{regs.HL:X8}, THA=0x{regs.THA:X8}, DITBASE=0x{regs.DITBASE:X8}";
        }
    }
}
