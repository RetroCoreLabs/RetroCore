// @MNEMONIC: CALLM
// @TYPE: Direct
//
// Direct template for CALLM and RTM instructions (68020+)
// NOTE: These instructions were introduced in 68020 but removed in 68040.
// Even Musashi does not properly emulate them — they are stubbed.
// Real-world usage is essentially zero.
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// CALLM — Call Module (68020+, removed in 68040).
        /// Module call mechanism that was never widely adopted.
        /// Stubbed: fetches extension word and computes EA but performs no module operation.
        ///
        /// Encoding: 0000 0110 11mm mMMM  (mask 0xFFC0, match 0x06C0)
        /// EA: Control addressing modes
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x06C0, Mnemonic = "CALLM", Cpu = CpuLevel.M68020, BaseCycles = 60,
            SourceEA = ValidEA.Control)]
        internal static void OpCALLM(ref CpuState cpu, ushort opcode)
        {
            // CALLM exists on 68020/030 only — removed in 68040
            if (cpu.Is040Plus != 0)
            {
                cpu.PendingTrap = TrapVector.IllegalInstruction;
                return;
            }

            // Fetch the argument count byte (extension word)
            MemoryAccess.FetchWord(ref cpu);

            // Compute EA (but don't use it — instruction is stubbed)
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);

            // Stub: no module call performed (matches Musashi behavior)

#if CYCLE_ACCURATE
            cpu.Cycles += 60;
#endif
        }

        /// <summary>
        /// RTM — Return from Module (68020+, removed in 68040).
        /// Module return mechanism that was never widely adopted.
        /// Stubbed: performs no operation.
        ///
        /// Encoding: 0000 0110 1100 rrrr  (mask 0xFFF0, match 0x06C0)
        /// Wait — RTM encoding is: 0000 0110 1100 xrrr where x=D/A, rrr=register
        /// Actually: 0000 0110 1100 rrrr  (mask 0xFFF0, match 0x06C0)
        ///
        /// Hmm, that conflicts with CALLM. Let me check:
        /// CALLM: 0000 0110 11mm mMMM — EA in bits 5:0
        /// RTM:   0000 0110 1100 rrrr — bits 5:4 = 00, bits 3:0 = D/A + register
        ///
        /// RTM has bits 5:4 = 00 and bit 3 = D/A flag, bits 2:0 = register.
        /// CALLM EA mode 000 (Dn) is not valid for Control EA, so no conflict.
        /// RTM mask = 0xFFF0, match = 0x06C0.
        /// </summary>
        [Opcode(Mask = 0xFFF0, Match = 0x06C0, Mnemonic = "RTM", Cpu = CpuLevel.M68020, BaseCycles = 19)]
        internal static void OpRTM(ref CpuState cpu, ushort opcode)
        {
            // RTM exists on 68020/030 only — removed in 68040
            if (cpu.Is040Plus != 0)
            {
                cpu.PendingTrap = TrapVector.IllegalInstruction;
                return;
            }

            // Stub: no module return performed (matches Musashi behavior)

#if CYCLE_ACCURATE
            cpu.Cycles += 19;
#endif
        }
