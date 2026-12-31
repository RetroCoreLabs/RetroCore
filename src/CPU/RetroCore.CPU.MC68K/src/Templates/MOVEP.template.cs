// @MNEMONIC: MOVEP
// @TYPE: Direct
//
// Direct template for MOVEP instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// MOVEP — Move Peripheral Data.
        /// Transfers data between a data register and alternate bytes of memory,
        /// starting at an address register indirect with displacement.
        /// Used for 8-bit peripherals on 16-bit bus (e.g., 68000 accessing 6800 peripherals).
        /// No flags affected.
        ///
        /// Encoding: 0000 rrr OOO 001 aaa (displacement follows)
        ///   rrr = data register
        ///   aaa = address register
        ///   OOO = opmode:
        ///     100 = word, memory-to-register
        ///     101 = long, memory-to-register
        ///     110 = word, register-to-memory
        ///     111 = long, register-to-memory
        ///
        /// Musashi:
        ///   movep 16 er . 0000...100001... (mask 0xF1F8, match 0x0108) — word mem→reg
        ///   movep 32 er . 0000...101001... (mask 0xF1F8, match 0x0148) — long mem→reg
        ///   movep 16 re . 0000...110001... (mask 0xF1F8, match 0x0188) — word reg→mem
        ///   movep 32 re . 0000...111001... (mask 0xF1F8, match 0x01C8) — long reg→mem
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0x0108, Mnemonic = "MOVEP", Cpu = CpuLevel.M68000, BaseCycles = 16)]
        internal static void OpMOVEP_Word_MemToReg(ref CpuState cpu, ushort opcode)
        {
            int dReg = (opcode >> 9) & 7;
            int aReg = opcode & 7;

            short disp = (short)MemoryAccess.FetchWord(ref cpu);
            uint addr = (uint)(RegisterAccess.ReadA(ref cpu, aReg) + disp);

            // Read two bytes from alternate addresses, high byte first
            uint hi = MemoryAccess.ReadByte(ref cpu, addr);
            uint lo = MemoryAccess.ReadByte(ref cpu, addr + 2);
            uint result = (hi << 8) | lo;

            // Write to lower word of data register, preserving upper word
            RegisterAccess.WriteD(ref cpu, dReg, result, OperationSize.Word);

#if CYCLE_ACCURATE
            cpu.Cycles += 16;
#endif
        }

        [Opcode(Mask = 0xF1F8, Match = 0x0148, Mnemonic = "MOVEP", Cpu = CpuLevel.M68000, BaseCycles = 24)]
        internal static void OpMOVEP_Long_MemToReg(ref CpuState cpu, ushort opcode)
        {
            int dReg = (opcode >> 9) & 7;
            int aReg = opcode & 7;

            short disp = (short)MemoryAccess.FetchWord(ref cpu);
            uint addr = (uint)(RegisterAccess.ReadA(ref cpu, aReg) + disp);

            // Read four bytes from alternate addresses
            uint b3 = MemoryAccess.ReadByte(ref cpu, addr);
            uint b2 = MemoryAccess.ReadByte(ref cpu, addr + 2);
            uint b1 = MemoryAccess.ReadByte(ref cpu, addr + 4);
            uint b0 = MemoryAccess.ReadByte(ref cpu, addr + 6);
            uint result = (b3 << 24) | (b2 << 16) | (b1 << 8) | b0;

            RegisterAccess.WriteD(ref cpu, dReg, result, OperationSize.Long);

#if CYCLE_ACCURATE
            cpu.Cycles += 24;
#endif
        }

        [Opcode(Mask = 0xF1F8, Match = 0x0188, Mnemonic = "MOVEP", Cpu = CpuLevel.M68000, BaseCycles = 16)]
        internal static void OpMOVEP_Word_RegToMem(ref CpuState cpu, ushort opcode)
        {
            int dReg = (opcode >> 9) & 7;
            int aReg = opcode & 7;

            short disp = (short)MemoryAccess.FetchWord(ref cpu);
            uint addr = (uint)(RegisterAccess.ReadA(ref cpu, aReg) + disp);
            uint value = RegisterAccess.ReadD(ref cpu, dReg);

            // Write two bytes to alternate addresses, high byte first
            MemoryAccess.WriteByte(ref cpu, addr, (byte)(value >> 8));
            MemoryAccess.WriteByte(ref cpu, addr + 2, (byte)value);

#if CYCLE_ACCURATE
            cpu.Cycles += 16;
#endif
        }

        [Opcode(Mask = 0xF1F8, Match = 0x01C8, Mnemonic = "MOVEP", Cpu = CpuLevel.M68000, BaseCycles = 24)]
        internal static void OpMOVEP_Long_RegToMem(ref CpuState cpu, ushort opcode)
        {
            int dReg = (opcode >> 9) & 7;
            int aReg = opcode & 7;

            short disp = (short)MemoryAccess.FetchWord(ref cpu);
            uint addr = (uint)(RegisterAccess.ReadA(ref cpu, aReg) + disp);
            uint value = RegisterAccess.ReadD(ref cpu, dReg);

            // Write four bytes to alternate addresses
            MemoryAccess.WriteByte(ref cpu, addr, (byte)(value >> 24));
            MemoryAccess.WriteByte(ref cpu, addr + 2, (byte)(value >> 16));
            MemoryAccess.WriteByte(ref cpu, addr + 4, (byte)(value >> 8));
            MemoryAccess.WriteByte(ref cpu, addr + 6, (byte)value);

#if CYCLE_ACCURATE
            cpu.Cycles += 24;
#endif
        }
