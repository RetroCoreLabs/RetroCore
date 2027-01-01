// @MNEMONIC: MMU
// @TYPE: Direct
//
// Direct template for 68030/68040 MMU instructions
// PMOVE, PFLUSH, PTEST, PLOAD — Line-F coprocessor ID 0
//
// Reference: "MC68030 Enhanced 32-Bit Microprocessor User's Manual" (Motorola, 3rd ed. 1992)
//   https://www.nxp.com/docs/en/reference-manual/MC68030UM.pdf
//   Section 9 — Memory Management Unit
//   Table 9-1 — PMOVE extension word encoding
//   Section 9.2 — PMOVE instruction format (TC, SRP, CRP, MMUSR)
//   Section 9.3 — Transparent Translation (TT0, TT1)
//
// Follows m68kmmu.h of MAME (https://github.com/mamedev/mame) in places,
// Copyright R. Belmont, Hans Ostermeyer, Sven Schnelle, BSD-3-Clause. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// 68030 MMU General Operations (PMOVE, PFLUSH, PTEST, PLOAD).
        /// Opcode: 1111 0000 00mm mMMM (coprocessor 0, type 00)
        ///
        /// Extension word determines operation:
        ///   Bits 15-13 = operation group
        ///   Operation decoded from extension word fields
        ///
        /// All are supervisor-only.
        /// </summary>
        // PFLUSHA uses EA=000/000 (no operand), PMOVE/PTEST/PLOAD use Control modes.
        // We must NOT restrict SourceEA here because PFLUSHA has EA bits = D0 (DataReg)
        // which is not in the Control set. The handler decodes the extension word to
        // determine the actual operation and only evaluates EA for instructions that need it.
        [Opcode(Mask = 0xFFC0, Match = 0xF000, Mnemonic = "MMU", Cpu = CpuLevel.M68030, BaseCycles = 8)]
        internal static void OpMMU030(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            ushort ext = MemoryAccess.FetchWord(ref cpu);
            cpu.InstructionDetail = ext;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // Musashi-style decoding: check specific bit patterns
            if ((ext & 0xFDE0) == 0x2000)
            {
                // PLOAD: bit 9 is 1 for PLOADR, bits 4-0 are the function code. An EC030 has no MMU and does
                // nothing.
                uint ploadEa = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);
                if (cpu.IsWithoutMmu == 0)
                    MmuTranslator.PreloadAtc(ref cpu, ploadEa, MmuFunctionCode(ref cpu, ext), (ext & 0x0200) != 0);
            }
            else if ((ext & 0xE200) == 0x2000)
            {
                // PFLUSH: (modes & 0xe200) == 0x2000
                MmuPflush(ref cpu, eaMode, eaReg, ext);
            }
            else if ((ext & 0xE000) == 0x8000)
            {
                // PTEST: (modes & 0xe000) == 0x8000
                MmuPtest(ref cpu, eaMode, eaReg, ext);
            }
            else
            {
                // PMOVE — move a value to/from a 68030 MMU register.
                //
                // Extension-word format (68030 Assembly Language Reference,
                // "PMOVE Instruction" p.611; == MC68030 UM Table 9-1):
                //   bit 15     = 0   (PMOVE format)
                //   bits 14-10 = MMU Register field  (FIVE bits — see the table
                //                in MmuPmoveToMmu)
                //   bit 9      = R/W (0 = to MMU, 1 = from MMU)
                //   bit 8      = FD  (flush-disable; PMOVEFD — don't flush the ATC)
                //
                // CRITICAL: the register is the full 5-bit field (bits 14-10),
                // NOT bits 12-10 alone. Decoding only 3 bits makes TT0 (00010)
                // alias SRP (10010) and TT1 (00011) alias CRP (10011) — only
                // bit 14 separates them. A 3-bit decode silently mis-routes a real
                // 68030 'PMOVE <ea>,TT0' (ext 0x0800) into SRP. See MmuPmoveToMmu.
                bool fromMmu = (ext & 0x0200) != 0;

                if (fromMmu)
                    MmuPmoveFromMmu(ref cpu, eaMode, eaReg, ext);
                else
                    MmuPmoveToMmu(ref cpu, eaMode, eaReg, ext);
            }
        }

        /// <summary>
        /// 68040 PFLUSH short forms.
        /// PFLUSHA: 0xF518 (mask 0xFFF8)
        /// PFLUSHAN: 0xF510 (mask 0xFFF8)
        /// PFLUSH (An): 0xF508 | reg (mask 0xFFF8)
        /// PFLUSHN (An): 0xF500 | reg (mask 0xFFF8)
        /// </summary>
        [Opcode(Mask = 0xFFE0, Match = 0xF500, Mnemonic = "MMU", Cpu = CpuLevel.M68040, BaseCycles = 4)]
        internal static void OpPFLUSH040(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }
            uint address = RegisterAccess.ReadA(ref cpu, opcode & 7);
            switch ((opcode >> 3) & 3)
            {
                case 0: Mc68040Mmu.FlushPage(ref cpu, address, isGlobalToo: false); break;
                case 1: Mc68040Mmu.FlushPage(ref cpu, address, isGlobalToo: true); break;
                case 2: Mc68040Mmu.FlushNotGlobal(ref cpu); break;
                default: MmuTranslator.FlushTlb(ref cpu); break;
            }
        }

        /// <summary>
        /// 68040 PTEST short forms.
        /// PTESTR (An): 0xF568 | reg (mask 0xFFF8)
        /// PTESTW (An): 0xF548 | reg (mask 0xFFF8)
        /// </summary>
        [Opcode(Mask = 0xFFD8, Match = 0xF548, Mnemonic = "MMU", Cpu = CpuLevel.M68040, BaseCycles = 4)]
        internal static void OpPTEST040(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            int reg = opcode & 7;
            bool isRead = (opcode & 0x20) != 0;
            uint addr = RegisterAccess.ReadA(ref cpu, reg);

            Mc68040Mmu.Test(ref cpu, addr, isRead);
        }

        // ================================================================
        // MMU internal helpers
        // ================================================================

        // The function code field of PTEST and PLOAD, bits 4-0: 10xxx is the number itself, 01rrr a data register,
        // 00001 is DFC and 00000 SFC.
        private static int MmuFunctionCode(ref CpuState cpu, ushort ext)
        {
            if ((ext & 0x10) != 0) return ext & 7;
            if ((ext & 0x08) != 0) return (int)(RegisterAccess.ReadD(ref cpu, ext & 7) & 7);
            return (int)((ext & 1) != 0 ? cpu.DFC : cpu.SFC) & 7;
        }

        // Section 9.7.2: page size, initial shift and the index widths up to the first zero are 32 bits together, and
        // a page is 256 bytes at least.
        private static bool IsTranslationControlValid(uint tc)
        {
            uint page = (tc >> 20) & 0xF;
            uint sum = page + ((tc >> 16) & 0xF);
            for (uint widths = tc & 0xFFFF; (widths & 0xF000) != 0; widths = (widths << 4) & 0xFFFF) sum += widths >> 12;
            return page >= 8 && sum == 32;
        }

        /// <summary>
        /// PMOVE to MMU register — write a value from memory into an MMU register.
        /// </summary>
        /// <remarks>
        /// The destination register is the PMOVE extension word's <b>MMU Register
        /// field, bits 14-10</b> — a FIVE-bit field, not bits 12-10. (Source:
        /// "68030 Assembly Language Reference" p.611, "PMOVE Instruction", which
        /// reproduces MC68030 UM Table 9-1.) Encodings used by the 68030:
        /// <code>
        ///   bits 14-10  register   size   write ext / read ext
        ///   00010       TT0        32-bit  0x0800 / 0x0A00
        ///   00011       TT1        32-bit  0x0C00 / 0x0E00
        ///   10000       TC         32-bit  0x4000 / 0x4200   (PMOVEFD: 0x4100)
        ///   10010       SRP        64-bit  0x4800 / 0x4A00
        ///   10011       CRP        64-bit  0x4C00 / 0x4E00
        ///   11000       MMUSR      16-bit  0x6000 / 0x6200   (FD must be 0)
        /// </code>
        /// WHY THE FULL 5 BITS MATTER (this has bitten us before): if you decode
        /// only bits 12-10 you get TC=000, SRP=010, CRP=011 — which happens to
        /// work for those three. But TT0=00010 then reads as 010 (= SRP) and
        /// TT1=00011 reads as 011 (= CRP). Bit 14 is the ONLY thing that tells a
        /// transparent-translation register apart from a root pointer. So a real
        /// 'PMOVE &lt;ea&gt;,TT0' (0x0800) decoded with 3 bits silently writes SRP.
        /// Bit 15 is 0 for PMOVE, so masking bits 14-10 with 0x1F is exact.
        /// </remarks>
        private static void MmuPmoveToMmu(ref CpuState cpu, AddressingMode eaMode, int eaReg, ushort ext)
        {
            // MMU Register field = extension-word bits 14-10 (five bits).
            int mmuRegister = (ext >> 10) & 0x1F;
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);
            if (cpu.IsWithoutMmu != 0 && mmuRegister >= 0x10 && mmuRegister <= 0x13) return;
            bool isWrong = false;

            switch (mmuRegister)
            {
                case 0x02: // TT0 — Transparent Translation 0 (stored in ITT0 on 68030)
                    cpu.ITT0 = MemoryAccess.ReadLong(ref cpu, ea);
                    break;
                case 0x03: // TT1 — Transparent Translation 1 (stored in ITT1 on 68030)
                    cpu.ITT1 = MemoryAccess.ReadLong(ref cpu, ea);
                    break;
                case 0x10: // TC — Translation Control (32-bit; bit 31 enables the MMU)
                    {
                        uint tc = MemoryAccess.ReadLong(ref cpu, ea);
                        isWrong = (tc & 0x80000000) != 0 && !IsTranslationControlValid(tc);
                        if (isWrong) tc &= 0x7FFFFFFF;
                        cpu.TC = tc;
                        cpu.MmuEnabled = (tc & 0x80000000) != 0 ? 1 : 0;
                        if (cpu.MmuEnabled != 0) cpu.InstructionDetail |= Mc68030Clocks.TranslationOn;
                    }
                    break;
                case 0x12: // SRP — Supervisor Root Pointer (64-bit: limit/DT long then aptr long)
                    {
                        uint rpHi = MemoryAccess.ReadLong(ref cpu, ea);
                        uint rpLo = MemoryAccess.ReadLong(ref cpu, ea + 4);
                        cpu.SRPLimit = rpHi;
                        cpu.SRP = rpLo;
                        isWrong = (rpHi & 3) == 0;
                    }
                    break;
                case 0x13: // CRP — CPU/User Root Pointer (64-bit: limit/DT long then aptr long)
                    {
                        uint rpHi = MemoryAccess.ReadLong(ref cpu, ea);
                        uint rpLo = MemoryAccess.ReadLong(ref cpu, ea + 4);
                        cpu.CRPLimit = rpHi;
                        cpu.CRP = rpLo;
                        isWrong = (rpHi & 3) == 0;
                    }
                    break;
                case 0x18: // MMUSR — MMU Status Register (16-bit)
                    cpu.MMUSR = MemoryAccess.ReadWord(ref cpu, ea);
                    break;
            }

            // Section 9.7.5.1: the translations that are kept are flushed, unless the FD bit is set. The value itself
            // was read above, with the old ones. With FD only the one PLOAD brought in stays: the others here are
            // many more than the chip has, and a program cannot count on them. See CpuState.AtcValid.
            if (mmuRegister == 0x10 || mmuRegister == 0x12 || mmuRegister == 0x13)
            {
                if ((ext & 0x0100) == 0) cpu.AtcValid = 0;
                MmuTranslator.FlushTlb(ref cpu);
            }

            // Section 9.7.5.3: the register is loaded, then the exception is taken.
            if (isWrong) cpu.PendingTrap = TrapVector.MmuConfiguration;
        }

        /// <summary>
        /// PMOVE from MMU register — read an MMU register and store it to memory.
        /// </summary>
        /// <remarks>
        /// Register selection is the same 5-bit MMU Register field (extension-word
        /// bits 14-10) documented on <see cref="MmuPmoveToMmu"/>; only the
        /// direction (bit 9 = R/W) differs.
        /// </remarks>
        private static void MmuPmoveFromMmu(ref CpuState cpu, AddressingMode eaMode, int eaReg, ushort ext)
        {
            // MMU Register field = extension-word bits 14-10 (five bits).
            int mmuRegister = (ext >> 10) & 0x1F;
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);

            switch (mmuRegister)
            {
                case 0x02: // TT0
                    MemoryAccess.WriteLong(ref cpu, ea, cpu.ITT0);
                    break;
                case 0x03: // TT1
                    MemoryAccess.WriteLong(ref cpu, ea, cpu.ITT1);
                    break;
                case 0x10: // TC
                    MemoryAccess.WriteLong(ref cpu, ea, cpu.TC);
                    break;
                case 0x12: // SRP (64-bit)
                    MemoryAccess.WriteLong(ref cpu, ea, cpu.SRPLimit);
                    MemoryAccess.WriteLong(ref cpu, ea + 4, cpu.SRP);
                    break;
                case 0x13: // CRP (64-bit)
                    MemoryAccess.WriteLong(ref cpu, ea, cpu.CRPLimit);
                    MemoryAccess.WriteLong(ref cpu, ea + 4, cpu.CRP);
                    break;
                case 0x18: // MMUSR (16-bit)
                    MemoryAccess.WriteWord(ref cpu, ea, (ushort)(cpu.MMUSR & 0xFFFF));
                    break;
            }
        }

        private static void MmuPflush(ref CpuState cpu, AddressingMode eaMode, int eaReg, ushort ext)
        {
            // PFLUSHA, PFLUSH by function code, and PFLUSH by function code and address (mode 110). All of them
            // flush everything here: what is flushed too much is searched again.
            if (((ext >> 10) & 7) == 6) EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);
            cpu.AtcValid = 0;
            MmuTranslator.FlushTlb(ref cpu);
        }

        private static void MmuPtest(ref CpuState cpu, AddressingMode eaMode, int eaReg, ushort ext)
        {
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);

            // Bits 12-10: how many tables to go through, 0 for the translation cache. Bit 9: 1 for PTESTR. Bit 8: an
            // address register gets the address of the last descriptor, its number is in bits 7-5.
            uint descriptor = MmuTranslator.TestAddress030(ref cpu, ea, MmuFunctionCode(ref cpu, ext), (ext & 0x0200) != 0, (ext >> 10) & 7);
            if ((ext & 0x0100) != 0) RegisterAccess.WriteA(ref cpu, (ext >> 5) & 7, descriptor);
        }
