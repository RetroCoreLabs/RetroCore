// @MNEMONIC: MOVEC
// @TYPE: Direct
//
// Direct template for MOVEC instruction (Move Control Register)
// 68010+ only — privileged instruction

// @SECTION: BODY

        /// <summary>
        /// MOVEC — Move Control Register.
        /// Moves between a control register (Rc) and a general register (Dn/An).
        /// Privileged — supervisor mode only. Always a 32-bit transfer.
        /// No condition codes affected.
        ///
        /// Bit 0 of opcode selects direction:
        ///   0x4E7A = control register → general register (Rc→Rn)
        ///   0x4E7B = general register → control register (Rn→Rc)
        ///
        /// Extension word format:
        ///   Bits 15:12 = A/D + register number (0-7=Dn, 8-15=An)
        ///   Bits 11:0  = control register code
        ///
        /// Control registers and their function in the processor:
        ///
        /// 68010+ registers:
        ///   SFC (0x000) — Source Function Code (3 bits: FC2-FC0)
        ///                  Controls address space for MOVES reads.
        ///                  FC values: 0=reserved, 1=user data, 2=user program,
        ///                  3=reserved/IO, 4=reserved, 5=supervisor data,
        ///                  6=supervisor program, 7=CPU space (interrupts/faults)
        ///   DFC (0x001) — Destination Function Code (3 bits: FC2-FC0)
        ///                  Controls address space for MOVES writes.
        ///                  Same FC values as SFC.
        ///   USP (0x800) — User Stack Pointer
        ///                  OS uses MOVEC to manipulate during context switches.
        ///   VBR (0x801) — Vector Base Register (32 bits)
        ///                  Relocates the exception vector table. Reset clears to 0.
        ///                  Essential for virtual memory (68010 bus error frame
        ///                  enables instruction restart after page fault).
        ///
        /// 68020+ registers:
        ///   CACR (0x002) — Cache Control Register
        ///                   68020: 4 bits (E,F,CE,C) mask 0x000F
        ///                   68030: EI,FI,IBE,ED,FD,DBE,WA are kept, mask 0x3313
        ///                   CE/C, and CEI/CI/CED/CD of the 68030, are write-only (read as 0)
        ///   CAAR (0x802) — Cache Address Register (68020/68030 only, removed in 68040)
        ///   MSP  (0x803) — Master Stack Pointer
        ///                   When M=1 in SR: SP is MSP (read/write current SP)
        ///                   When M=0 in SR: MSP is stored separately
        ///   ISP  (0x804) — Interrupt Stack Pointer
        ///                   When M=0 in SR: SP is ISP (read/write current SP)
        ///                   When M=1 in SR: ISP is stored separately
        ///
        /// Cycle timing (real hardware):
        ///   Rc→Rn: 68010=12, 68020+=6
        ///   Rn→Rc: 68010=10, 68020+=12
        /// </summary>
        [Opcode(Mask = 0xFFFE, Match = 0x4E7A, Mnemonic = "MOVEC", Cpu = CpuLevel.M68010, BaseCycles = 12)]
        internal static void OpMOVEC(ref CpuState cpu, ushort opcode)
        {
            // Must be in supervisor mode
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            // Read extension word: A/D|Register|ControlRegisterCode
            ushort extWord = MemoryAccess.FetchWord(ref cpu);
            cpu.InstructionDetail = extWord;
            int regNum = (extWord >> 12) & 0xF;
            int crCode = extWord & 0xFFF;

            // Direction: bit 0 of opcode
            // 0 = control register → general register (0x4E7A, Rc→Rn)
            // 1 = general register → control register (0x4E7B, Rn→Rc)
            bool toControl = (opcode & 1) != 0;

            if (toControl)
            {
                // Rn → Rc: Read from general register, write to control register
                uint value;
                if (regNum < 8)
                {
                    value = RegisterAccess.ReadD(ref cpu, regNum);
                }
                else
                {
                    value = RegisterAccess.ReadA(ref cpu, regNum - 8);
                }

                // Write to control register with proper masking per Motorola spec
                switch (crCode)
                {
                    case 0x000: // SFC — Source Function Code (3 bits only)
                        // FC2:FC0 select address space: user/supervisor data/program/CPU space
                        // Upper 29 bits are ignored on write, always read as zero
                        cpu.SFC = value & 7;
                        break;

                    case 0x001: // DFC — Destination Function Code (3 bits only)
                        // FC2:FC0 select address space for MOVES writes
                        // Upper 29 bits are ignored on write, always read as zero
                        cpu.DFC = value & 7;
                        break;

                    case 0x800: // USP — User Stack Pointer
                        // Full 32-bit value; OS manipulates during context switches
                        cpu.USP = value;
                        break;

                    case 0x801: // VBR — Vector Base Register
                        // Full 32-bit value; exception vector address = VBR + (vector * 4)
                        // Reset clears to 0 (68000-compatible vector table at address 0)
                        cpu.VBR = value;
                        break;

                    case 0x002: // CACR — Cache Control Register (68020/030, different on 68040)
                        if (cpu.Is020Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        if (cpu.Is040Plus != 0)
                        {
                            // Only the bits the chip has are kept. The two that clear the branch cache of a 68060 act at
                            // once; its pipeline finds them in InstructionDetail.
                            if (cpu.Is060 != 0) cpu.InstructionDetail |= value & Mc68060Pipeline.ClearBranches;
                            cpu.CACR = value & Mc68040Caches.BitsOfTheControlRegister(ref cpu);
                            Mc68040Caches.UpdateEnabled(ref cpu);
                        }
                        else if (cpu.CpuLevel >= CpuLevel.M68030)
                        {
                            // 68030: CD, CED, CI and CEI act at once and are not kept (MC68030 User's Manual, 6.3.1).
                            cpu.CACR = value & 0x3313u;
                            MemoryAccess.UpdateInstructionCacheControl(ref cpu, value);
                        }
                        else
                        {
                            // 68020: bits 3:0 (E=enable, F=freeze, CE=clear entry, C=clear)
                            cpu.CACR = value & 0x0F;
                            MemoryAccess.UpdateInstructionCacheControl(ref cpu, value);
                        }
                        break;

                    case 0x802: // CAAR — Cache Address Register (68020/030 only, removed in 68040+)
                        if (cpu.Is020Plus == 0 || cpu.Is040Plus != 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        cpu.CAAR = value;
                        break;

                    case 0x808: // PCR — Processor Configuration Register (68060 only)
                        if (cpu.Is060 == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        WriteConfiguration060(ref cpu, value);
                        break;

                    case 0x003: // TC — Translation Control (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        Mc68040Mmu.WriteControl(ref cpu, value);
                        break;

                    case 0x004: // ITT0 — Instruction Transparent Translation 0 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        Mc68040Mmu.WriteBlock(ref cpu, ref cpu.ITT0, value);
                        break;

                    case 0x005: // ITT1 — Instruction Transparent Translation 1 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        Mc68040Mmu.WriteBlock(ref cpu, ref cpu.ITT1, value);
                        break;

                    case 0x006: // DTT0 — Data Transparent Translation 0 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        Mc68040Mmu.WriteBlock(ref cpu, ref cpu.DTT0, value);
                        break;

                    case 0x007: // DTT1 — Data Transparent Translation 1 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        Mc68040Mmu.WriteBlock(ref cpu, ref cpu.DTT1, value);
                        break;

                    case 0x803: // MSP — Master Stack Pointer (68020+)
                        if (cpu.Is020Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        // If M=1 in SR: MSP is the current SP, write to A7
                        // If M=0 in SR: MSP is stored separately
                        if (cpu.MasterFlag != 0)
                        {
                            RegisterAccess.WriteA(ref cpu, 7, value);
                        }
                        else
                        {
                            cpu.MSP = value;
                        }
                        break;

                    case 0x804: // ISP — Interrupt Stack Pointer (68020+)
                        if (cpu.Is020Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        // If M=0 in SR: ISP is the current SP (SSP), write to A7
                        // If M=1 in SR: ISP is stored separately as SSP
                        if (cpu.MasterFlag != 0)
                        {
                            cpu.SSP = value;
                        }
                        else
                        {
                            RegisterAccess.WriteA(ref cpu, 7, value);
                        }
                        break;

                    case 0x805: // MMUSR — MMU Status Register (68040 only: a 68060 has none)
                        if (cpu.Is040Plus == 0 || cpu.Is060 != 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        cpu.MMUSR = value;
                        break;

                    case 0x806: // URP — User Root Pointer (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        cpu.URP = value;
                        break;

                    case 0x807: // SRP — Supervisor Root Pointer (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        cpu.SRP = value;
                        break;

                    default:
                        // Unknown control register code — illegal instruction
                        cpu.PendingTrap = TrapVector.IllegalInstruction;
                        return;
                }

                // Rn→Rc: 68010=10 cycles, 68020+=12 cycles
                cpu.Cycles += cpu.Is020Plus != 0 ? 12 : 10;
            }
            else
            {
                // Rc → Rn: Read from control register, write to general register
                uint value;
                switch (crCode)
                {
                    case 0x000: // SFC — returns only lower 3 bits, upper bits read as zero
                        value = cpu.SFC;
                        break;

                    case 0x001: // DFC — returns only lower 3 bits, upper bits read as zero
                        value = cpu.DFC;
                        break;

                    case 0x800: // USP
                        value = cpu.USP;
                        break;

                    case 0x801: // VBR
                        value = cpu.VBR;
                        break;

                    case 0x002: // CACR (68020+)
                        if (cpu.Is020Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        if (cpu.CpuLevel >= CpuLevel.M68030)
                        {
                            // The bits that only act were left out when it was written.
                            value = cpu.CACR;
                        }
                        else
                        {
                            // 68020: E, F only (CE/C are write-only)
                            value = cpu.CACR & 0x03u;
                        }
                        break;

                    case 0x802: // CAAR (68020/030 only, removed in 68040+)
                        if (cpu.Is020Plus == 0 || cpu.Is040Plus != 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.CAAR;
                        break;

                    case 0x808: // PCR — Processor Configuration Register (68060 only)
                        if (cpu.Is060 == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.PCR;
                        break;

                    case 0x003: // TC (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.TC;
                        break;

                    case 0x004: // ITT0 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.ITT0;
                        break;

                    case 0x005: // ITT1 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.ITT1;
                        break;

                    case 0x006: // DTT0 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.DTT0;
                        break;

                    case 0x007: // DTT1 (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.DTT1;
                        break;

                    case 0x805: // MMUSR (68040 only: a 68060 has none)
                        if (cpu.Is040Plus == 0 || cpu.Is060 != 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.MMUSR;
                        break;

                    case 0x806: // URP (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.URP;
                        break;

                    case 0x807: // SRP (68040+)
                        if (cpu.Is040Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        value = cpu.SRP;
                        break;

                    case 0x803: // MSP (68020+)
                        if (cpu.Is020Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        // If M=1: MSP is current SP; If M=0: MSP stored separately
                        value = cpu.MasterFlag != 0
                            ? RegisterAccess.ReadA(ref cpu, 7)
                            : cpu.MSP;
                        break;

                    case 0x804: // ISP (68020+)
                        if (cpu.Is020Plus == 0)
                        {
                            cpu.PendingTrap = TrapVector.IllegalInstruction;
                            return;
                        }
                        // If M=0: ISP is current SP (SSP); If M=1: ISP stored as SSP
                        value = cpu.MasterFlag != 0
                            ? cpu.SSP
                            : RegisterAccess.ReadA(ref cpu, 7);
                        break;

                    default:
                        cpu.PendingTrap = TrapVector.IllegalInstruction;
                        return;
                }

                // Write to general register (always 32-bit long transfer)
                if (regNum < 8)
                {
                    RegisterAccess.WriteD(ref cpu, regNum, value, OperationSize.Long);
                }
                else
                {
                    RegisterAccess.WriteA(ref cpu, regNum - 8, value);
                }

                // Rc→Rn: 68010=12 cycles, 68020+=6 cycles
                cpu.Cycles += cpu.Is020Plus != 0 ? 6 : 12;
            }
        }
