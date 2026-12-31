// @MNEMONIC: MMU
// @TYPE: Direct
//
// Direct template for 68030/68040 MMU instructions
// PMOVE, PFLUSH, PTEST, PLOAD — Line-F coprocessor ID 0
//
// Reference: "MC68030 Enhanced 32-Bit Microprocessor User's Manual" (Motorola, 3rd ed. 1992)
//   https://bitsavers.org/components/motorola/68000/MC68030_Users_Manual_3ed_1992.pdf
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
                // PLOAD: (modes & 0xfde0) == 0x2000. Preload the single-entry ATC with the
                // translation of <ea> under the CURRENT MMU state. The IIci MMU on/off trap
                // handler relies on this so the TC operand stays correctly mapped across the
                // following PMOVEFD CRP swap (see CpuState.AtcValid / MmuTranslator.PreloadAtc).
                uint ploadEa = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);
                MmuTranslator.PreloadAtc(ref cpu, ploadEa);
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
            // Drop every cached translation — the OS issues PFLUSH after editing page
            // descriptors in memory, so the software TLB must re-walk afterwards.
            MmuTranslator.FlushTlb(ref cpu);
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

            MmuTranslator.TestAddress(ref cpu, addr, isRead);
        }

        // ================================================================
        // MMU internal helpers
        // ================================================================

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
                    }
                    break;
                case 0x13: // CRP — CPU/User Root Pointer (64-bit: limit/DT long then aptr long)
                    {
                        uint rpHi = MemoryAccess.ReadLong(ref cpu, ea);
                        uint rpLo = MemoryAccess.ReadLong(ref cpu, ea + 4);
                        cpu.CRPLimit = rpHi;
                        cpu.CRP = rpLo;
                    }
                    break;
                case 0x18: // MMUSR — MMU Status Register (16-bit)
                    cpu.MMUSR = MemoryAccess.ReadWord(ref cpu, ea);
                    break;
            }

            // ATC flush semantics (operand was already read above, so a PLOAD'd entry was used
            // for THIS access first): a PMOVE to TC always flushes the ATC; a PMOVE to CRP/SRP
            // flushes UNLESS the FD (flush-disable, ext bit 8) form was used. PMOVEFD CRP/SRP keeps
            // the preloaded entry alive so the IIci handler's in-place root swap stays consistent.
            if (mmuRegister == 0x10
                || ((mmuRegister == 0x12 || mmuRegister == 0x13) && (ext & 0x0100) == 0))
                cpu.AtcValid = 0;

            // The multi-entry software TLB (MmuTranslator) is more conservative than the single
            // PLOAD ATC: ANY change to the active mapping registers (TC / CRP / SRP) makes its
            // OTHER cached pages stale, so it is flushed on every root/control change — including
            // the FD form, which only protects the single explicitly-preloaded PLOAD entry above.
            if (mmuRegister == 0x10 || mmuRegister == 0x12 || mmuRegister == 0x13)
                MmuTranslator.FlushTlb(ref cpu);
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
            // PFLUSH (all variants: PFLUSHA / PFLUSH fc,mask / PFLUSHN): drop ATC entries.
            // We model a single-entry ATC (CpuState.AtcValid) used by the IIci MMU-reload handler;
            // any PFLUSH conservatively invalidates it (the ROM never relies on selective retention
            // of our one entry — only PMOVEFD does, which is handled in MmuPmoveToMmu).
            cpu.AtcValid = 0;

            // Drop every multi-entry software-TLB translation too — the OS issues PFLUSH after
            // editing page descriptors in memory, so all cached walks must be discarded.
            MmuTranslator.FlushTlb(ref cpu);
        }

        private static void MmuPtest(ref CpuState cpu, AddressingMode eaMode, int eaReg, ushort ext)
        {
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);
            bool isRead = (ext & 0x0100) != 0;

            MmuTranslator.TestAddress(ref cpu, ea, isRead);
        }
