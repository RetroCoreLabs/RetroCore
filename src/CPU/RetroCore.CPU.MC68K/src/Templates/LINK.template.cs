// @MNEMONIC: LINK
// @TYPE: Direct
//
// Direct template for LINK instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// LINK — Link and Allocate.
        /// Pushes address register onto stack, copies SP to An, adds displacement to SP.
        /// No flags affected.
        ///
        /// Encoding: 0100 1110 0101 0yyy (16-bit displacement follows)
        ///   yyy = address register
        ///
        /// Musashi:
        ///   link 16 . a7 0100111001010111 (mask 0xFFFF, match 0x4E57) — special A7 case
        ///   link 16 . .  0100111001010... (mask 0xFFF8, match 0x4E50)
        ///
        /// Operation: push An; An = SP; SP = SP + d16
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x4E50, Mnemonic = "LINK", Cpu = CpuLevel.M68000, BaseCycles = 16)]
        internal static void OpLINK(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;

            // Fetch 16-bit signed displacement
            short displacement = (short)MemoryAccess.FetchWord(ref cpu);

            if (reg == 7)
            {
                // Special A7 case: SP-4, write SP to (SP), then add displacement
                uint sp = RegisterAccess.ReadA(ref cpu, 7);
                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, sp);
                sp = (uint)(sp + displacement);
                RegisterAccess.WriteA(ref cpu, 7, sp);
            }
            else
            {
                // Normal case: push An, An = SP, SP += displacement
                uint an = RegisterAccess.ReadA(ref cpu, reg);

                // Push An onto stack
                uint sp = RegisterAccess.ReadA(ref cpu, 7) - 4;
                RegisterAccess.WriteA(ref cpu, 7, sp);
                MemoryAccess.WriteLong(ref cpu, sp, an);

                // An = SP (after push)
                RegisterAccess.WriteA(ref cpu, reg, sp);

                // SP += signed displacement
                sp = (uint)(sp + displacement);
                RegisterAccess.WriteA(ref cpu, 7, sp);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 16;
#endif
        }

        /// <summary>
        /// LINK.L — Link and Allocate with 32-bit displacement (68020+).
        /// Same as LINK but with long displacement for larger stack frames.
        ///
        /// Encoding: 0100 1000 0000 1yyy (mask 0xFFF8, match 0x4808)
        ///   yyy = address register
        ///
        /// Operation: push An; An = SP; SP = SP + d32
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x4808, Mnemonic = "LINK", Cpu = CpuLevel.M68020, BaseCycles = 20)]
        internal static void OpLINKL(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;

            // Fetch 32-bit signed displacement
            int displacement = (int)MemoryAccess.FetchLong(ref cpu);

            if (reg == 7)
            {
                // Special A7 case: SP-4, write SP to (SP), then add displacement
                uint sp = RegisterAccess.ReadA(ref cpu, 7);
                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, sp);
                sp = (uint)(sp + displacement);
                RegisterAccess.WriteA(ref cpu, 7, sp);
            }
            else
            {
                // Normal case: push An, An = SP, SP += displacement
                uint an = RegisterAccess.ReadA(ref cpu, reg);

                // Push An onto stack
                uint sp = RegisterAccess.ReadA(ref cpu, 7) - 4;
                RegisterAccess.WriteA(ref cpu, 7, sp);
                MemoryAccess.WriteLong(ref cpu, sp, an);

                // An = SP (after push)
                RegisterAccess.WriteA(ref cpu, reg, sp);

                // SP += signed displacement
                sp = (uint)(sp + displacement);
                RegisterAccess.WriteA(ref cpu, 7, sp);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 20;
#endif
        }
