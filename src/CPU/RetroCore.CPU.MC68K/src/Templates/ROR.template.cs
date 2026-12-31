// @MNEMONIC: ROR
// @BASE_MATCH: E018
// @TYPE: Rotate
// @DIRECTION: Right
//
// Template for ROR instruction — generates 7 specialized methods
// Musashi reference: m68k_in.c (ror handlers)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: HEADER

        // ROR — Rotate Right
        //
        // Rotates all bits of the operand to the right. The LSB is rotated
        // into the MSB and into C. X is not affected. V is always cleared.
        //
        // Condition Codes: X=- N=✓ Z=✓ V=0 C=✓

// @SECTION: REGISTER_IMM

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int origShift = ((opcode >> 9) - 1) & 7;
            origShift++;  // Convert 0-7 to 1-8
            int shift = origShift & ({{SIZEMAX}} - 1);

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};
            uint res = ((src >> shift) | (src << ({{SIZEMAX}} - shift))) & {{SIZEMASK}};

            RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});

            cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
            cpu.NotZFlag = (int)res;
            cpu.CFlag = (int)(src << (9 - origShift));
            cpu.VFlag = 0;
            // X unchanged

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}} + (origShift << 1);
#endif
        }

// @SECTION: REGISTER_REG

        [Opcode(Mask = {{MASK}}, Match = {{MATCH}}, Mnemonic = "{{MNEMONIC}}", Cpu = CpuLevel.M68000, BaseCycles = {{CYCLES}})]
        internal static void Op{{MNEMONIC}}_{{SIZE}}_{{SUFFIX}}(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int dx = (opcode >> 9) & 7;
            int origShift = (int)(RegisterAccess.ReadD(ref cpu, dx) & 0x3F);

            uint src = RegisterAccess.ReadD(ref cpu, dy) & {{SIZEMASK}};

            if (origShift == 0)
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
            cpu.Cycles += {{CYCLES}} + (origShift << 1);
#endif

            int shift = origShift & ({{SIZEMAX}} - 1);
            if (shift != 0)
            {
                uint res = ((src >> shift) | (src << ({{SIZEMAX}} - shift))) & {{SIZEMASK}};
                RegisterAccess.WriteD(ref cpu, dy, res, OperationSize.{{SIZE}});
                cpu.CFlag = (int)((src >> ((shift - 1) & ({{SIZEMAX}} - 1))) << 8);
                cpu.NFlag = (int)(res >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)res;
                cpu.VFlag = 0;
            }
            else
            {
                // shift mod size == 0: value unchanged, C = MSB
                cpu.CFlag = (int)((src >> ({{SIZEMAX}} - 1)) << 8);
                cpu.NFlag = (int)(src >> ({{SIZEMAX}} - 8));
                cpu.NotZFlag = (int)src;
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
            uint res = ((src >> 1) | (src << 15)) & 0xFFFF;

            MemoryAccess.WriteWord(ref cpu, ea, (ushort)res);

            cpu.NFlag = (int)(res >> 8);
            cpu.NotZFlag = (int)res;
            cpu.CFlag = (int)(src << 8);  // LSB to bit 8
            cpu.VFlag = 0;
            // X unchanged

#if CYCLE_ACCURATE
            cpu.Cycles += {{CYCLES}};
#endif
        }
