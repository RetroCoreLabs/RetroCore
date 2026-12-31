// @MNEMONIC: LSR
// @BASE_MATCH: E008
// @TYPE: Logical
// @DIRECTION: Right
//
// Template for LSR instruction — generates 7 specialized methods
// Musashi reference: m68k_in.c (lsr handlers)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: HEADER

        // LSR — Logical Shift Right
        //
        // Shifts all bits of the operand to the right. Zero is shifted
        // into the MSB. The LSB is shifted into C and X. V is always cleared.
        //
        // Condition Codes: X=✓ N=✓ Z=✓ V=0 C=✓

// @SECTION: REGISTER_IMM

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int shift = ((opcode >> 9) - 1) & 7;
            shift++;  // Convert 0-7 to 1-8

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
            uint res = src >> shift;

            RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});

            cpu.NFlag = 0;
            cpu.NotZFlag = (int)res;
            cpu.XFlag = cpu.CFlag = (int)(src << (9 - shift));
            cpu.VFlag = 0;

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (shift << 1);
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
                uint res = src >> count;
                RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = (int)((src >> (count - 1)) << 8);
                cpu.NFlag = 0;
                cpu.NotZFlag = (int)res;
                cpu.VFlag = 0;
            }
            else if (count == {{SIZEMAX}})
            {
                RegisterAccess.WriteD(ref cpu, dy, 0, OperationSize.{{SIZE}});
                cpu.XFlag = cpu.CFlag = (int)((src >> ({{SIZEMAX}} - 1)) << 8);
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
            uint res = src >> 1;

            MemoryAccess.WriteWord(ref cpu, ea, (ushort)res);

            cpu.NFlag = 0;
            cpu.NotZFlag = (int)res;
            cpu.XFlag = cpu.CFlag = (int)(src << 8);  // LSB to bit 8
            cpu.VFlag = 0;

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}};
#endif
        }
