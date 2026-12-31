// @MNEMONIC: LSL
// @BASE_MATCH: E108
// @TYPE: Logical
// @DIRECTION: Left
//
// Template for LSL instruction — generates 7 specialized methods
// Musashi reference: m68k_in.c (lsl handlers)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: HEADER

        // LSL — Logical Shift Left
        //
        // Shifts all bits of the operand to the left. The MSB is shifted
        // into C and X. Zero is shifted into the LSB. V is always cleared.
        //
        // Condition Codes: X=✓ N=✓ Z=✓ V=0 C=✓

// @SECTION: REGISTER_IMM

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int count = ((opcode >> 9) - 1) & 7;
            count++;  // Convert 0-7 to 1-8

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
            uint res = (uint)((ulong)src << count) & {{SIZEMASK}};

            RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});

            cpu.XFlag = cpu.CFlag = (int)((ulong)src << count >> ({{SIZEMAX}} - 8));
            cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
            cpu.NotZFlag = (int)res;
            cpu.VFlag = 0;

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (count << 1);
#endif
        }

// @SECTION: REGISTER_REG

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int dx = (opcode >> 9) & 7;
            int count = (int)(RegisterAccess.ReadD(ref cpu, dx) & 0x3F);

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};

            if (count == 0)
            {
                cpu.CFlag = 0;
                cpu.NFlag = (int)(src >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)src;
                cpu.VFlag = 0;
#if CYCLE_ACCURATE
                cpu.Cycles += {{CYCLES}};
#endif
                return;
            }

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (count << 1);
#endif

            if (count < {{SIZEMAX}})
            {
                uint res = (uint)((ulong)src << count) & {{SIZEMASK}};
                RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = (int)((ulong)src << count >> ({{SIZEMAX}} - 8));
                cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)res;
                cpu.VFlag = 0;
            }
            else if (count == {{SIZEMAX}})
            {
                RegisterAccess.WriteD(ref cpu, dy, 0, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = (int)((src & 1) << 8);
                cpu.NFlag = 0;
                cpu.NotZFlag = 0;
                cpu.VFlag = 0;
            }
            else
            {
                cpu.InstructionDetail = 1;
                RegisterAccess.WriteD(ref cpu, dy, 0, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = 0;
                cpu.NFlag = 0;
                cpu.NotZFlag = 0;
                cpu.VFlag = 0;
            }
        }

// @SECTION: MEMORY

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, SourceEA = ValidEA.MemoryAlterable, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_Mem(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Word);
#if CYCLE_ACCURATE
            EACycles.Add(ref cpu, mode, reg, OperationSize.Word);
#endif
            uint src = MemoryAccess.ReadWord(ref cpu, ea);
            uint res = (src << 1) & 0xFFFF;

            MemoryAccess.WriteWord(ref cpu, ea, (ushort)res);

            cpu.NFlag = (int)(res >> 8);
            cpu.NotZFlag = (int)res;
            cpu.XFlag = cpu.CFlag = (int)(src >> 7);  // Bit 15 to bit 8
            cpu.VFlag = 0;

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}};
#endif
        }
