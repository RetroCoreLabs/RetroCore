// @MNEMONIC: UNLK
// @TYPE: Direct
//
// Direct template for UNLK instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// UNLK — Unlink.
        /// Restores SP from An, then pops An from stack.
        /// No flags affected.
        ///
        /// Encoding: 0100 1110 0101 1yyy
        ///   yyy = address register
        ///
        /// Musashi:
        ///   unlk 32 . a7 0100111001011111 (mask 0xFFFF, match 0x4E5F)
        ///   unlk 32 . .  0100111001011... (mask 0xFFF8, match 0x4E58)
        ///
        /// Operation: SP = An; An = (SP); SP += 4
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x4E58, Mnemonic = "UNLK", Cpu = CpuLevel.M68000, BaseCycles = 12)]
        internal static void OpUNLK(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;

            if (reg == 7)
            {
                // Special A7 case: A7 = (A7)
                uint sp = RegisterAccess.ReadA(ref cpu, 7);
                uint value = MemoryAccess.ReadLong(ref cpu, sp);
                RegisterAccess.WriteA(ref cpu, 7, value);
            }
            else
            {
                // SP = An
                uint an = RegisterAccess.ReadA(ref cpu, reg);
                RegisterAccess.WriteA(ref cpu, 7, an);

                // An = (SP), SP += 4
                uint sp = RegisterAccess.ReadA(ref cpu, 7);
                uint value = MemoryAccess.ReadLong(ref cpu, sp);
                RegisterAccess.WriteA(ref cpu, reg, value);
                RegisterAccess.WriteA(ref cpu, 7, sp + 4);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 12;
#endif
        }
